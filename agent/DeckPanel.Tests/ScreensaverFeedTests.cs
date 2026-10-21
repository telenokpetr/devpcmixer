using System.IO.Pipes;
using System.Text.Json;
using DeckPanel.Agent.Server;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Config;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;
using DeckPanel.Core.Weather;

namespace DeckPanel.Tests;

public sealed class ScreensaverFeedTests
{
    [Fact]
    public void TelemetryAclUsesTheUserSidRatherThanTheAdministratorsOwner()
    {
        if(!OperatingSystem.IsWindows())return;
        using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
        using var pipe=ScreensaverPipeSecurity.CreateServer("DeckPanel-Acl-Test-"+Guid.NewGuid().ToString("N"));
        var acl=pipe.GetAccessControl();
        Assert.Equal(identity.User,acl.GetOwner(typeof(System.Security.Principal.SecurityIdentifier)));
        var rules=acl.GetAccessRules(true,false,typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.IO.Pipes.PipeAccessRule>().ToArray();
        Assert.NotEmpty(rules);foreach(var rule in rules)Assert.Equal(identity.User,rule.IdentityReference);
        Assert.False(pipe.CanRead);Assert.True(pipe.CanWrite);
    }
    [Fact]
    public void FaderUsesDefaultRenderOutputIncludingHardwareVolumeAndMute()
    {
        var sample = new ScreensaverSnapshot(new(), null, new Dictionary<string,double?>(), 0);
        var result = sample.WithMainOutput(new AudioDeviceDef[] {
            new("mic","Mic",true,false,"capture",.9f),
            new("other","Other",false,false,"render",1),
            new("main","Sinilink",true,false,"render",.3f,true,true,"sinilink") });
        Assert.Equal(30,result.MainVolume!.Value,3);
        Assert.True(result.MainMuted);
        Assert.Equal(0,result.Master); // signal level is independent of the volume position
        Assert.Null(sample.WithMainOutput(new[] {new AudioDeviceDef("main","Offline",true,false,VolumeAvailable:false)}).MainVolume);
        Assert.Null(sample.WithMainOutput(new[] {new AudioDeviceDef("main","Invalid",true,false,Volume:float.NaN)}).MainVolume);
    }

    [Fact]
    public async Task PreviewAndFullscreenReceiveLiveSignalAndMainSimultaneously()
    {
        if (!OperatingSystem.IsWindows()) return;
        var config = new AgentConfig();
        var state = new AgentState(new ConfigStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".json")),config,"test");
        var backend = new Audio();
        using var mixer = new MixerService(config.Mixer,state.SyncRoot,()=>{},()=>backend);
        using var metrics = new MetricsService(new Metrics());
        using var weather = new WeatherService(config,state.SyncRoot,new Weather());
        var pipeName = "DeckPanel-Test-"+Guid.NewGuid().ToString("N");
        using var feed = new ScreensaverFeed(state,mixer,metrics,weather,pipeName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        mixer.Start(); await feed.StartAsync(timeout.Token);
        try
        {
            using var preview = new NamedPipeClientStream(".",pipeName,PipeDirection.In,PipeOptions.Asynchronous);
            using var full = new NamedPipeClientStream(".",pipeName,PipeDirection.In,PipeOptions.Asynchronous);
            await preview.ConnectAsync(timeout.Token); await full.ConnectAsync(timeout.Token);
            ScreensaverPipeSecurity.ValidateServer(preview);ScreensaverPipeSecurity.ValidateServer(full);
            using var r1 = new StreamReader(preview);using var r2 = new StreamReader(full);
            async Task<ScreensaverSnapshot> ReadUntil(StreamReader reader,Func<ScreensaverSnapshot,bool> ready)
            {
                while(true)
                {
                    var line=await reader.ReadLineAsync(timeout.Token);
                    Assert.NotNull(line);
                    var sample=JsonSerializer.Deserialize<ScreensaverSnapshot>(line,ConfigStore.JsonOptions)!;
                    if(ready(sample))return sample;
                }
            }
            await Task.WhenAll(ReadUntil(r1,s=>s.Master>0),ReadUntil(r2,s=>s.Master>0));
            backend.Peak=0;backend.Volume=.75f;
            var both=await Task.WhenAll(ReadUntil(r1,s=>s.Master==0 && s.MainVolume>74),ReadUntil(r2,s=>s.Master==0 && s.MainVolume>74));
            Assert.All(both,s=>Assert.Equal(75,s.MainVolume!.Value,2));
            Assert.Equal(2,mixer.VuSubscribers);
        }
        finally { await feed.StopAsync(CancellationToken.None); }
        Assert.Equal(0,mixer.VuSubscribers);Assert.Equal(0,metrics.SubscriberCount);
    }

    private sealed class Audio : IAudioBackend
    {
        public volatile float Peak=.1f,Volume=.3f;
        public string DeviceName=>"Test";
        public IReadOnlyList<AudioSession> GetSessions()=>Array.Empty<AudioSession>();
        public void SetSession(string id,float? v,bool? m)=>throw new Exception("Read-only saver wrote volume");
        public float GetPeak(string id)=>0;
        public float? GetOutputPeak()=>Peak;
        public OutputVolumeState GetOutputVolume(string? id=null)=>new("main",Volume,false);
        public MicState? GetMic()=>null;
        public void SetMic(float? v,bool? m)=>throw new Exception("Read-only saver wrote mic");
        public float GetMicPeak()=>0;
        public IReadOnlyList<AudioDeviceDef> GetDevices()=>new[]{new AudioDeviceDef("main","Test",true,false,"render",Volume)};
        public bool SetDefaultDevice(string id)=>false;
        public void SetDeviceVolume(string id,float? v,bool? m)=>throw new Exception("Read-only saver wrote Main");
        public void Dispose(){}
    }
    private sealed class Metrics : IMetricsSource
    {
        public HardwareInfo GetInfo()=>new(null,1,null,16,Array.Empty<DriveInfoDto>());
        public MetricsSample Sample()=>new(0,new Dictionary<string,double?>{{"cpu.load",12}},Array.Empty<double>());
        public IReadOnlyList<string> Warnings=>Array.Empty<string>();
        public void Dispose(){}
    }
    private sealed class Weather : IWeatherSource
    {public Task<WeatherReading?> FetchAsync(double latitude,double longitude,CancellationToken ct)=>Task.FromResult<WeatherReading?>(null);}
}
