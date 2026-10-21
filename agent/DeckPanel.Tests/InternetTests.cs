using System.Net;
using System.Text.Json;
using DeckPanel.Agent.Network;
using DeckPanel.Core.Models;
using DeckPanel.Core.Network;

namespace DeckPanel.Tests;
public sealed class InternetTests
{
    [Fact] public void HourlyScheduleDoesNotDependOnOpenBrowsers()
    {
        var now=DateTimeOffset.UtcNow;
        Assert.True(InternetMonitor.Due(true,null,now));
        Assert.False(InternetMonitor.Due(false,null,now));
        Assert.False(InternetMonitor.Due(true,now-TimeSpan.FromMinutes(59),now));
        Assert.True(InternetMonitor.Due(true,now-TimeSpan.FromHours(1),now));
    }
    [Theory][InlineData("https://dom.ru/")][InlineData("host:8080")][InlineData("a;shutdown")][InlineData("")]
    public void ProviderAcceptsOnlyHostOrAddress(string host)
    {using var json=JsonDocument.Parse(JsonSerializer.Serialize(new{automatic=true,providerHost=host}));Assert.Throws<ArgumentException>(()=>PanelSettingsValidation.ReadInternet(json.RootElement));}
    [Fact] public async Task PanelsShareOneJobAndRepeatedTapsAreCoalesced()
    {
        var cfg=new AgentConfig();var probe=new Probe();using var monitor=new InternetMonitor(cfg,new object(),probe);
        var first=monitor.CheckAsync();await monitor.CheckAsync();Assert.True(monitor.Current.Busy);Assert.Equal(1,probe.Calls);
        probe.Complete.SetResult(new(DateTimeOffset.UtcNow,cfg.Internet.ProviderHost,30,0,5,0,100,1024));
        await first;await monitor.CheckAsync();Assert.False(monitor.Current.Busy);Assert.Equal(1,probe.Calls);Assert.Equal(100,monitor.Current.Report!.DownloadMbps);
    }
    [Fact] public async Task SpeedDownloadStopsAtEightMiBEvenWhenServerIgnoresRange()
    {
        var stream=new CountingStream(GoogleInternetProbe.MaximumBytes*4L);
        using var probe=new GoogleInternetProbe(new Handler(stream));
        var result=await probe.DownloadAsync(CancellationToken.None);
        Assert.Equal(GoogleInternetProbe.MaximumBytes,result.Bytes);Assert.Equal(GoogleInternetProbe.MaximumBytes,stream.ReadBytes);Assert.NotNull(result.Mbps);
    }
    [Fact] public async Task TinyOrFailedResponsesCannotBecomeSpeedReadings()
    {
        using var probe=new GoogleInternetProbe(new Handler(new CountingStream(80)));
        var result=await probe.DownloadAsync(CancellationToken.None);Assert.Null(result.Mbps);Assert.NotNull(result.Error);
    }
    private sealed class Probe : IInternetProbe
    {
        public int Calls;public TaskCompletionSource<InternetReport> Complete=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<InternetReport> CheckAsync(string host,CancellationToken ct){Calls++;return Complete.Task;}
    }
    private sealed class Handler(Stream data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {Assert.Equal("dl.google.com",request.RequestUri!.Host);Assert.Equal(GoogleInternetProbe.MaximumBytes-1,request.Headers.Range!.Ranges.Single().To);return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(data)});}
    }
    private sealed class CountingStream(long length) : Stream
    {
        public long ReadBytes;public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>length;
        public override long Position{get=>ReadBytes;set=>throw new NotSupportedException();}
        public override int Read(byte[] buffer,int offset,int count){var n=(int)Math.Min(count,length-ReadBytes);ReadBytes+=n;return n;}
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default){var n=(int)Math.Min(buffer.Length,length-ReadBytes);ReadBytes+=n;return ValueTask.FromResult(n);}
        public override void Flush(){}public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int n)=>throw new NotSupportedException();
    }
}
