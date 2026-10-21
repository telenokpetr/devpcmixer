using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using DeckPanel.Core.Config;
using DeckPanel.Core.Models;

namespace DeckPanel.Screensaver;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length >= 2 && args[0] is "--render-test" or "--render-motion-test")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
            var width=args.Length>2 && int.TryParse(args[2],out var w)?Math.Clamp(w,160,3840):1024;
            var height=args.Length>3 && int.TryParse(args[3],out var h)?Math.Clamp(h,120,2160):768;
            var flags=args.Length>4 && int.TryParse(args[4],out var f)?f:7;
            var fixture = new ScreensaverSnapshot(new(){ShowWeather=(flags&1)!=0,ShowSystem=(flags&2)!=0,ShowAudio=(flags&4)!=0},new("Саратов",12,3,"OVERCAST",3.2,DateTimeOffset.UtcNow,9,78,.1,"RP5",PressureMmHg:773),
                new Dictionary<string,double?> { ["cpu.load"]=19,["cpu.temp"]=45,["ram.used"]=16.8,["disk.activity"]=8,["disk.temp"]=34 },80,35);
            using var sample = new Feed(fixture);
            using var form = new SaverWindow(sample,new(0,0,width,height));
            using var image = new Bitmap(width,height); form.DrawToBitmap(image,new(0,0,width,height)); image.Save(args[1]);
            if(args[0]=="--render-motion-test")
            {
                sample.SetFixture(fixture with { Master=20, MainVolume=85, MainMuted=true });
                for(var frame=0;frame<30;frame++)form.AdvanceFrame();
                using var after=new Bitmap(width,height);form.DrawToBitmap(after,new(0,0,width,height));after.Save(args[1]+".after.png");
                int Changed(Rectangle bounds)
                {var changed=0;for(var y=bounds.Top;y<bounds.Bottom;y++)for(var x=bounds.Left;x<bounds.Right;x++)if(image.GetPixel(x,y)!=after.GetPixel(x,y))changed++;return changed;}
                var bounds=form.DynamicBounds;var needle=Changed(bounds.Meter);var fader=Changed(bounds.Fader);
                File.WriteAllText(args[1]+".json",JsonSerializer.Serialize(new{needlePixelsChanged=needle,faderPixelsChanged=fader}));
                if(needle==0 || fader==0)throw new InvalidOperationException("Native signal or Main indicator did not update");
            }
            return;
        }
        var options = ScreensaverArguments.Parse(args);
        if (options.Mode == "invalid") return;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (options.Mode == "configure")
        {
            var port = 4780;
            try
            {
                // Read only the port needed for navigation; never load/create or persist a configuration.
                using var doc = JsonDocument.Parse(File.ReadAllText(ConfigStore.DefaultPath()));
                if (doc.RootElement.TryGetProperty("port", out var value) && value.TryGetInt32(out var configured) && configured is > 0 and < 65536) port = configured;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            try { Process.Start(new ProcessStartInfo($"http://localhost:{port}/?view=settings&section=clock") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
            return;
        }
        using var feed = new Feed();
        if (options.Mode == "preview")
        {
            if (!SaverWindow.ValidParent((nint)options.Parent)) return;
            Application.Run(new SaverWindow(feed, Rectangle.Empty, (nint)options.Parent)); return;
        }
        using var context = new SaverContext(feed);
        Application.Run(context);
    }
}

internal sealed class Feed : IDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly Task _task;
    private readonly bool _fixture;
    private volatile ScreensaverSnapshot? _latest;
    private long _received;
    public ScreensaverSnapshot? Latest => DateTime.UtcNow.Ticks - Interlocked.Read(ref _received) < TimeSpan.FromSeconds(5).Ticks ? _latest : null;
    public Feed() { _task = Task.Run(Read); }
    public Feed(ScreensaverSnapshot sample) { _fixture=true; _latest=sample; _received=DateTime.UtcNow.Ticks; _task=Task.CompletedTask; }
    internal void SetFixture(ScreensaverSnapshot sample)
    { if(!_fixture)throw new InvalidOperationException("Fixture only");_latest=sample;Interlocked.Exchange(ref _received,DateTime.UtcNow.Ticks); }
    private async Task Read()
    {
        while (!_cancel.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", ScreensaverPipe.Name, PipeDirection.In,
                    PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous);
                await pipe.ConnectAsync(2000, _cancel.Token);
                ScreensaverPipeSecurity.ValidateServer(pipe);
                using var reader = new StreamReader(pipe);
                while (!_cancel.IsCancellationRequested && pipe.IsConnected)
                {
                    var line = await reader.ReadLineAsync(_cancel.Token);
                    if (line is null) break;
                    if (line.Length > 128_000) break;
                    var sample = JsonSerializer.Deserialize<ScreensaverSnapshot>(line, ConfigStore.JsonOptions);
                    if (sample is not null) { _latest = sample; Interlocked.Exchange(ref _received, DateTime.UtcNow.Ticks); }
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or JsonException or OperationCanceledException or UnauthorizedAccessException) { }
            try { await Task.Delay(1500, _cancel.Token); } catch (OperationCanceledException) { }
        }
    }
    public void Dispose() { _cancel.Cancel(); try { _task.Wait(2500); } catch (AggregateException) { } _cancel.Dispose(); }
}

internal sealed class SaverContext : ApplicationContext
{
    private readonly Feed _feed;
    private readonly List<SaverWindow> _windows = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    public SaverContext(Feed feed)
    {
        _feed = feed; _timer.Tick += (_, _) => UpdateWindows(); UpdateWindows(); _timer.Start();
    }
    private void UpdateWindows()
    {
        var all = _feed.Latest?.Settings.AllMonitors ?? false;
        var screens = all ? Screen.AllScreens : new[] { Screen.PrimaryScreen ?? Screen.AllScreens[0] };
        foreach (var screen in screens)
        {
            if (_windows.Any(w => w.Bounds == screen.Bounds)) continue;
            var window = new SaverWindow(_feed, screen.Bounds);
            window.FormClosed += (_, _) => ExitThread(); _windows.Add(window); window.Show();
        }
        // Preserve open windows for the lifetime of a saver invocation; topology changes exit cleanly.
        if (_windows.Any(w => !Screen.AllScreens.Any(s => s.Bounds == w.Bounds))) ExitThread();
    }
    protected override void ExitThreadCore()
    {
        _timer.Stop(); foreach (var window in _windows.ToArray()) { if (!window.IsDisposed) window.Dispose(); }
        base.ExitThreadCore();
    }
    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}
