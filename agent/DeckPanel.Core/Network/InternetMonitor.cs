namespace DeckPanel.Core.Network;

public sealed class InternetConfig
{
    public bool Automatic { get; set; } = true;
    public string ProviderHost { get; set; } = "speedtest.saratov.ertelecom.ru";
}
public sealed record InternetReport(DateTimeOffset CheckedAt, string ProviderHost,
    double? GooglePingMs, double GoogleLossPercent, double? ProviderPingMs, double ProviderLossPercent,
    double? DownloadMbps, long DownloadBytes, string? GoogleError=null, string? ProviderError=null, string? DownloadError=null);
public sealed record InternetState(bool Automatic, string ProviderHost, bool Busy, InternetReport? Report);
public interface IInternetProbe { Task<InternetReport> CheckAsync(string providerHost,CancellationToken ct); }

/// <summary>One shared job for every panel. No browser timers or duplicate hourly downloads.</summary>
public sealed class InternetMonitor(Models.AgentConfig config, object sync, IInternetProbe probe) : IDisposable
{
    private readonly CancellationTokenSource _stop=new();
    private readonly SemaphoreSlim _gate=new(1,1);
    private Task? _loop;
    private bool _busy;
    private DateTimeOffset? _started;
    private InternetReport? _report;
    public event Action<InternetState>? Changed;
    public InternetState Current { get { lock(sync)return new(config.Internet.Automatic,config.Internet.ProviderHost,_busy,_report); } }
    public static bool Due(bool automatic,DateTimeOffset? last,DateTimeOffset now)=>automatic && (last is null || now-last>=TimeSpan.FromHours(1));
    public void Start()=>_loop??=Task.Run(async()=>
    {
        try
        {
            await Task.Delay(3000,_stop.Token);
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(10));
            do
            {
                bool due;lock(sync)due=Due(config.Internet.Automatic,_started,DateTimeOffset.UtcNow);
                if(due)await CheckAsync();
            }while(await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch(OperationCanceledException){}
    });
    public void ConfigChanged(){lock(sync){if(_report?.ProviderHost!=config.Internet.ProviderHost)_report=null;}Changed?.Invoke(Current);}
    public async Task CheckAsync()
    {
        if(!await _gate.WaitAsync(0,_stop.Token))return;
        try
        {
            string host;
            lock(sync)
            {
                // Repeated taps cannot start another download within ten seconds.
                if(_started is not null && DateTimeOffset.UtcNow-_started<TimeSpan.FromSeconds(10))return;
                _busy=true;_started=DateTimeOffset.UtcNow;host=config.Internet.ProviderHost;
            }
            Changed?.Invoke(Current);
            InternetReport report;
            try{report=await probe.CheckAsync(host,_stop.Token);}
            catch(OperationCanceledException)when(_stop.IsCancellationRequested){return;}
            catch(Exception){report=new(DateTimeOffset.UtcNow,host,null,100,null,100,null,0,DownloadError:"Проверка не завершена");}
            lock(sync){if(config.Internet.ProviderHost==host)_report=report;}
        }
        finally{lock(sync)_busy=false;_gate.Release();Changed?.Invoke(Current);}
    }
    public void Dispose(){_stop.Cancel();try{_loop?.Wait(2000);}catch(AggregateException){} _stop.Dispose();}
}
