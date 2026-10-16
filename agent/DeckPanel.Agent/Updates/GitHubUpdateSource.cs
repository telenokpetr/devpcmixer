using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeckPanel.Core.Updates;

namespace DeckPanel.Agent.Updates;

/// <summary>Релизы из приватного репозитория GitHub по токену только для чтения. Берётся только установщик DeckPanel-Setup-*.exe.</summary>
internal sealed class GitHubUpdateSource : IUpdateSource, IDisposable
{
    private static readonly Regex AssetName = new(@"^DeckPanel-Setup-[0-9][0-9A-Za-z.\-]*\.exe$", RegexOptions.Compiled);
    private static readonly Regex RepoName = new(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };

    private static HttpRequestMessage Request(UpdateConfig cfg, string url, string accept)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("DeckPanel-Agent", "1"));
        req.Headers.Accept.ParseAdd(accept);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Token);
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return req;
    }

    public async Task<(UpdateLookup Result, UpdateInfo? Info)> GetLatestAsync(UpdateConfig cfg, CancellationToken ct)
    {
        if (!RepoName.IsMatch(cfg.Repo)) return (UpdateLookup.Failed, null);
        using var req = Request(cfg, $"https://api.github.com/repos/{cfg.Repo}/releases/latest", "application/vnd.github+json");
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return (cfg.Token.Length > 0 ? UpdateLookup.NoReleases : UpdateLookup.NoAccess, null);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (UpdateLookup.NoAccess, null);
        if (!res.IsSuccessStatusCode) return (UpdateLookup.Failed, null);

        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (string.IsNullOrEmpty(tag) || !root.TryGetProperty("assets", out var assets)) return (UpdateLookup.NoReleases, null);
        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (name is null || !AssetName.IsMatch(name)) continue;
            var url = a.GetProperty("url").GetString()!;
            var size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            return (UpdateLookup.Found, new UpdateInfo(tag.TrimStart('v'), name, url, size, notes.Length > 2000 ? notes[..2000] : notes));
        }
        return (UpdateLookup.NoReleases, null);
    }

    public async Task<string> DownloadAsync(UpdateConfig cfg, UpdateInfo info, string directory, CancellationToken ct)
    {
        if (!AssetName.IsMatch(info.AssetName) || !info.AssetUrl.StartsWith("https://api.github.com/", StringComparison.Ordinal))
            throw new InvalidOperationException("Недопустимый файл обновления");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, info.AssetName);
        using var req = Request(cfg, info.AssetUrl, "application/octet-stream");
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        await using (var file = File.Create(path))
            await res.Content.CopyToAsync(file, ct);
        if (info.Size > 0 && new FileInfo(path).Length != info.Size)
        {
            File.Delete(path);
            throw new InvalidOperationException("Файл скачался не полностью");
        }
        return path;
    }

    public void Dispose() => _http.Dispose();
}
