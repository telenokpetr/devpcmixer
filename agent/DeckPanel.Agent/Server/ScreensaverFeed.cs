using System.IO.Pipes;
using System.Text.Json;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;
using DeckPanel.Core.Weather;
using Microsoft.Extensions.Hosting;

namespace DeckPanel.Agent.Server;

internal sealed class ScreensaverFeed(AgentState state, MixerService mixer, MetricsService metrics, WeatherService weather, string? pipeName = null, DeckPanel.Core.Network.InternetMonitor? internet = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        var clients = new List<Task>();
        try
        {
        while (!stoppingToken.IsCancellationRequested)
        {
            clients.RemoveAll(t => t.IsCompleted);
            // The Windows preview may stay connected while a full-screen saver starts.
            if (clients.Count >= 8) { await Task.WhenAny(clients); continue; }
            var pipe = ScreensaverPipeSecurity.CreateServer(pipeName ?? ScreensaverPipe.Name);
            try { await pipe.WaitForConnectionAsync(stoppingToken); }
            catch { await pipe.DisposeAsync(); throw; }
            clients.Add(ServeAsync(pipe, stoppingToken));
        }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally { await Task.WhenAll(clients); }
    }
    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        await using (pipe)
        {
            double? master = null;
            void Sample(VuSample sample) { lock (state.SyncRoot) master = sample.Levels.TryGetValue("master", out var value) ? value : null; }
            var subscribed = false;
            try
            {
                mixer.VuSampled += Sample; mixer.SubscribeVu(); metrics.Subscribe(); subscribed = true;
                using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                while (pipe.IsConnected && !stoppingToken.IsCancellationRequested)
                {
                    ScreensaverSnapshot snapshot;
                    lock (state.SyncRoot)
                    {
                        var cfg = state.Config.Screensaver;
                        snapshot = new(new() { AllMonitors = cfg.AllMonitors, ShowWeather = cfg.ShowWeather, ShowSystem = cfg.ShowSystem, ShowAudio = cfg.ShowAudio },
                            weather.Current, metrics.Last?.Values.ToDictionary(p => p.Key, p => p.Value is { } value && double.IsFinite(value) ? (double?)value : null) ?? new Dictionary<string, double?>(), master);
                        snapshot = snapshot.WithMainOutput(mixer.GetDevices());
                        snapshot = snapshot with { Internet=internet?.Current };
                    }
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    await writer.WriteLineAsync(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(Core.Config.ConfigStore.JsonOptions) { WriteIndented = false }).AsMemory(), timeout.Token);
                    await Task.Delay(33, stoppingToken);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException) { }
            finally { if (subscribed) { mixer.VuSampled -= Sample; mixer.UnsubscribeVu(); metrics.Unsubscribe(); } }
        }
    }
}
