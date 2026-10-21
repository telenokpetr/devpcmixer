using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FrodoMic;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var port = builder.Configuration.GetValue<int?>("port") ?? 4781;
if (port is < 1024 or > 65535) throw new ArgumentOutOfRangeException("port");
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = WaveClip.MaxBytes);
var folder = builder.Configuration["data-dir"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrodoMicTest", "clips");
Directory.CreateDirectory(folder);
var pin = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
var tokens = new HashSet<string>(StringComparer.Ordinal);
var gate = new object();
var uploading = new SemaphoreSlim(1);
var failures = new Queue<DateTimeOffset>();
var clips = new List<ReceivedClip>();
foreach (var saved in new DirectoryInfo(folder).EnumerateFiles("*.wav").Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), "N", out _)).OrderByDescending(f => f.LastWriteTimeUtc))
{
    if (clips.Count >= 20) { saved.Delete(); continue; }
    try
    {
        if (saved.Length > WaveClip.MaxBytes) continue;
        var seconds = WaveClip.Validate(File.ReadAllBytes(saved.FullName));
        clips.Add(new ReceivedClip(Path.GetFileNameWithoutExtension(saved.Name), saved.LastWriteTimeUtc, Math.Round(seconds, 2), (int)saved.Length));
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
}
var app = builder.Build();
bool Local(HttpContext c) => c.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
bool Authorized(HttpContext c)
{
    var header = c.Request.Headers.Authorization.ToString();
    if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(header[7..])));
    lock (gate) return tokens.Contains(hash);
}
app.Use(async (ctx, next) =>
{
    var host = ctx.Request.Host.Host;
    var origin = ctx.Request.Headers.Origin.ToString();
    bool trustedHost = IPAddress.TryParse(host, out _) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) || host.Equals(Environment.MachineName + ".local", StringComparison.OrdinalIgnoreCase);
    bool sameOrigin = string.IsNullOrEmpty(origin) || Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
        uri.Scheme == "http" && uri.Authority.Equals(ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
    if (!trustedHost || !sameOrigin) { ctx.Response.StatusCode = 403; return; }
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; media-src 'self'; frame-ancestors 'none'; base-uri 'none'";
    await next();
});
app.MapGet("/api/info", () => new { product = "frodo-mic-test", version = "0.1.0", sampleRate = 16000, channels = 1, maxSeconds = 60 });
app.MapGet("/api/setup", (HttpContext ctx) => Local(ctx)
    ? Results.Json(new { pin, port, clipsFolder = folder }) : Results.StatusCode(403));
app.MapPost("/api/pair", async (HttpContext ctx) =>
{
    lock (gate)
    {
        while (failures.TryPeek(out var time) && time < DateTimeOffset.UtcNow.AddMinutes(-1)) failures.Dequeue();
        if (failures.Count >= 5) return Results.Json(new { message = "Слишком много попыток. Подожди минуту." }, statusCode: 429);
    }
    if (ctx.Request.ContentLength is null or > 1024) return Results.StatusCode(400);
    try
    {
        var request = await JsonSerializer.DeserializeAsync<PairRequest>(ctx.Request.Body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ctx.RequestAborted);
        var input = Encoding.UTF8.GetBytes(request?.Pin ?? "");
        if (!CryptographicOperations.FixedTimeEquals(input, Encoding.UTF8.GetBytes(pin)))
        {
            lock (gate) failures.Enqueue(DateTimeOffset.UtcNow);
            return Results.Json(new { message = "Неверный PIN." }, statusCode: 403);
        }
        lock (gate)
        {
            if (tokens.Count >= 16) return Results.Json(new { message = "Лимит тестовых подключений. Перезапусти приёмник." }, statusCode: 429);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            tokens.Add(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))));
            return Results.Json(new { token });
        }
    }
    catch (JsonException) { return Results.StatusCode(400); }
});
app.MapPost("/api/clips", async (HttpContext ctx) =>
{
    if (!Authorized(ctx)) return Results.StatusCode(401);
    if (ctx.Request.ContentType?.Split(';')[0] is not ("audio/wav" or "audio/x-wav")) return Results.StatusCode(415);
    if (ctx.Request.ContentLength is null or < 44 or > WaveClip.MaxBytes) return Results.StatusCode(413);
    if (!await uploading.WaitAsync(0, ctx.RequestAborted)) return Results.StatusCode(429);
    try
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var data = new MemoryStream();
        var buffer = new byte[8192]; int count;
        while ((count = await ctx.Request.Body.ReadAsync(buffer, timeout.Token)) != 0)
        {
            if (data.Length + count > WaveClip.MaxBytes) return Results.StatusCode(413);
            data.Write(buffer, 0, count);
        }
        var bytes = data.ToArray();
        var seconds = WaveClip.Validate(bytes);
        var id = Guid.NewGuid().ToString("N");
        var file = Path.Combine(folder, id + ".wav");
        await File.WriteAllBytesAsync(file, bytes, timeout.Token);
        var clip = new ReceivedClip(id, DateTimeOffset.UtcNow, Math.Round(seconds, 2), bytes.Length);
        lock (gate)
        {
            clips.Insert(0, clip);
            while (clips.Count > 20) { var old = clips[^1]; File.Delete(Path.Combine(folder, old.Id + ".wav")); clips.RemoveAt(clips.Count - 1); }
        }
        return Results.Json(new { id, seconds = clip.Seconds, sampleRate = 16000, channels = 1 });
    }
    catch (InvalidDataException e) { return Results.Json(new { message = e.Message }, statusCode: 400); }
    catch (OperationCanceledException) { return Results.StatusCode(408); }
    finally { uploading.Release(); }
});
app.MapGet("/api/clips", (HttpContext ctx) =>
{
    if (!Local(ctx)) return Results.StatusCode(403);
    lock (gate) return Results.Json(clips.ToArray());
});
app.MapGet("/api/clips/{id}.wav", (HttpContext ctx, string id) =>
{
    if (!Local(ctx)) return Results.StatusCode(403);
    lock (gate)
    {
        if (!clips.Any(c => c.Id == id)) return Results.NotFound();
        return Results.File(Path.Combine(folder, id + ".wav"), "audio/wav", enableRangeProcessing: true);
    }
});
app.MapPost("/api/stop", (HttpContext ctx) =>
{
    if (!Local(ctx)) return Results.StatusCode(403);
    app.Lifetime.StopApplication(); return Results.Ok();
});
app.MapGet("/{file?}", (HttpContext ctx, string? file) =>
{
    if (!Local(ctx)) return Results.StatusCode(403);
    var name = file is null or "" ? "index.html" : file;
    if (name is not ("index.html" or "receiver.js" or "receiver.css")) return Results.NotFound();
    return Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", name), name.EndsWith(".js") ? "text/javascript" : name.EndsWith(".css") ? "text/css" : "text/html");
});
Console.WriteLine($"Frodo Mic Test: http://localhost:{port}/ (Ctrl+C — остановить)");
await app.RunAsync();

record PairRequest(string? Pin);
record ReceivedClip(string Id, DateTimeOffset ReceivedAt, double Seconds, int Bytes);
