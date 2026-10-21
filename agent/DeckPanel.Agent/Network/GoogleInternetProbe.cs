using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Http.Headers;
using DeckPanel.Core.Network;

namespace DeckPanel.Agent.Network;

public sealed class GoogleInternetProbe(HttpMessageHandler? handler=null) : IInternetProbe, IDisposable
{
    public const int MaximumBytes=8*1024*1024;
    // Fixed Google-hosted object, never an arbitrary URL supplied by a browser.
    public static readonly Uri DownloadUri=new("https://dl.google.com/linux/direct/google-chrome-stable_current_amd64.deb");
    private readonly HttpClient _http=new(handler ?? new SocketsHttpHandler{AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.None}){Timeout=TimeSpan.FromSeconds(12)};
    public async Task<InternetReport> CheckAsync(string providerHost,CancellationToken ct)
    {
        var google=PingAsync("8.8.8.8",ct);var provider=PingAsync(providerHost,ct);var download=DownloadAsync(ct);
        await Task.WhenAll(google,provider,download);
        return new(DateTimeOffset.UtcNow,providerHost,google.Result.Ms,google.Result.Loss,provider.Result.Ms,provider.Result.Loss,
            download.Result.Mbps,download.Result.Bytes,google.Result.Error,provider.Result.Error,download.Result.Error);
    }
    private static async Task<(double? Ms,double Loss,string? Error)> PingAsync(string host,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(6500);
        var replies=new List<long>();
        try
        {
            var addresses=await Dns.GetHostAddressesAsync(host,timeout.Token);
            var address=addresses.FirstOrDefault(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork) ?? addresses.First();
            using var ping=new Ping();
            for(var i=0;i<3;i++)
            {
                var reply=await ping.SendPingAsync(address,1200,new byte[32],new PingOptions(64,true)).WaitAsync(timeout.Token);
                if(reply.Status==IPStatus.Success)replies.Add(reply.RoundtripTime);
            }
            return(replies.Count==0?null:Math.Round(replies.Average(),1),(3-replies.Count)*100d/3,replies.Count==0?"Нет ответа ICMP":null);
        }
        catch(Exception e)when(e is PingException or System.Net.Sockets.SocketException or OperationCanceledException or InvalidOperationException)
        {return(null,100,"Нет ответа ICMP");}
    }
    internal async Task<(double? Mbps,long Bytes,string? Error)> DownloadAsync(CancellationToken ct)
    {
        long bytes=0;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,DownloadUri);
            request.Headers.Range=new RangeHeaderValue(0,MaximumBytes-1);request.Headers.CacheControl=new(){NoCache=true};
            request.Headers.AcceptEncoding.ParseAdd("identity");request.Headers.UserAgent.ParseAdd("DeckPanel/0.3");
            using var response=await _http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer=new byte[64*1024];var elapsed=Stopwatch.StartNew();
            while(bytes<MaximumBytes)
            {
                var count=await stream.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,MaximumBytes-bytes)),timeout.Token);
                if(count==0)break;bytes+=count;
            }
            return bytes<1024*1024?(null,bytes,"Недостаточно данных для замера")
                :(Math.Round(bytes*8/elapsed.Elapsed.TotalSeconds/1_000_000,1),bytes,null);
        }
        catch(Exception e)when(e is HttpRequestException or IOException or OperationCanceledException)
        {return(null,bytes,"Google: замер скачивания недоступен");}
    }
    public void Dispose()=>_http.Dispose();
}
