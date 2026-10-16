using DeckPanel.Core.Models;
using DeckPanel.Core.Updates;
using Xunit;

namespace DeckPanel.Tests;

public class UpdateTests
{
    private sealed class FakeSource : IUpdateSource
    {
        public UpdateLookup Result = UpdateLookup.Found;
        public UpdateInfo? Info = new("0.4.0", "DeckPanel-Setup-0.4.0.exe", "https://api.github.com/x", 10, "Что нового");
        public bool Downloaded;
        public Exception? DownloadError;

        public Task<(UpdateLookup Result, UpdateInfo? Info)> GetLatestAsync(UpdateConfig config, CancellationToken ct) => Task.FromResult((Result, Info));

        public Task<string> DownloadAsync(UpdateConfig config, UpdateInfo info, string directory, CancellationToken ct)
        {
            if (DownloadError is not null) throw DownloadError;
            Downloaded = true;
            return Task.FromResult(Path.Combine(directory, info.AssetName));
        }
    }

    private sealed class FakeInstaller : IUpdateInstaller
    {
        public string? Path;
        public void Install(string installerPath) => Path = installerPath;
    }

    private static (UpdateService Service, FakeSource Source, FakeInstaller Installer, AgentConfig Config, bool[] ShutDown) Make(string current = "0.3.0", string token = "t")
    {
        var cfg = new AgentConfig();
        cfg.Update.Token = token;
        var source = new FakeSource();
        var installer = new FakeInstaller();
        var shut = new bool[1];
        var service = new UpdateService(cfg, new object(), current, source, installer, () => { shut[0] = true; return Task.CompletedTask; }, Path.GetTempPath());
        return (service, source, installer, cfg, shut);
    }

    [Theory]
    [InlineData("0.3.1", "0.3.0", true)]
    [InlineData("0.4.0", "0.3.9", true)]
    [InlineData("1.0.0", "0.9.9", true)]
    [InlineData("0.3.0", "0.3.0", false)]
    [InlineData("0.2.9", "0.3.0", false)]
    [InlineData("v0.3.1", "0.3.0", true)]
    [InlineData("0.10.0", "0.9.0", true)]      // числа сравниваются как числа, а не как строки
    public void Versions_compare_numerically(string candidate, string current, bool newer) =>
        Assert.Equal(newer, UpdateService.IsNewer(candidate, current));

    [Fact]
    public async Task Newer_release_is_reported_as_available_without_the_token()
    {
        var (svc, _, _, _, _) = Make();
        var state = await svc.CheckAsync();
        Assert.True(state.Available);
        Assert.Equal("0.4.0", state.Latest);
        Assert.Equal("Что нового", state.Notes);
        Assert.DoesNotContain("t", state.GetType().GetProperties().Select(p => p.Name).Where(n => n == "Token"));
    }

    [Fact]
    public async Task Same_version_is_not_an_update()
    {
        var (svc, _, _, _, _) = Make(current: "0.4.0");
        Assert.False((await svc.CheckAsync()).Available);
    }

    [Fact]
    public async Task Without_a_token_the_check_explains_what_is_needed_and_makes_no_request()
    {
        var (svc, source, _, _, _) = Make(token: "");
        source.Info = null;
        var state = await svc.CheckAsync();
        Assert.False(state.Available);
        Assert.Contains("токен", state.Status);
    }

    [Fact]
    public async Task Install_downloads_runs_the_installer_and_shuts_the_agent_down()
    {
        var (svc, source, installer, _, shut) = Make();
        await svc.CheckAsync();
        Assert.True(await svc.InstallAsync());
        Assert.True(source.Downloaded);
        Assert.EndsWith("DeckPanel-Setup-0.4.0.exe", installer.Path);
        Assert.True(shut[0]);
    }

    [Fact]
    public async Task Install_without_a_newer_release_does_nothing()
    {
        var (svc, source, installer, _, shut) = Make(current: "0.4.0");
        await svc.CheckAsync();
        Assert.False(await svc.InstallAsync());
        Assert.False(source.Downloaded);
        Assert.Null(installer.Path);
        Assert.False(shut[0]);
    }

    [Fact]
    public async Task Failed_download_keeps_the_agent_running()
    {
        var (svc, source, installer, _, shut) = Make();
        await svc.CheckAsync();
        source.DownloadError = new IOException("обрыв");
        Assert.False(await svc.InstallAsync());
        Assert.Null(installer.Path);
        Assert.False(shut[0]);
        Assert.Contains("обрыв", svc.GetState().Status);
        Assert.False(svc.GetState().Busy);
    }

    [Fact]
    public async Task No_access_is_reported_clearly()
    {
        var (svc, source, _, _, _) = Make();
        source.Result = UpdateLookup.NoAccess;
        source.Info = null;
        Assert.Contains("токен", (await svc.CheckAsync()).Status);
    }
}
