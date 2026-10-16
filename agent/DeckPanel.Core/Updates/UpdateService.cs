using DeckPanel.Core.Models;

namespace DeckPanel.Core.Updates;

/// <summary>Проверяет наличие новой версии и по подтверждению скачивает и запускает установщик.</summary>
public sealed class UpdateService : IDisposable
{
    private readonly AgentConfig _agent;
    private readonly object _sync;
    private readonly string _current;
    private readonly IUpdateSource _source;
    private readonly IUpdateInstaller _installer;
    private readonly Func<Task> _shutdown;
    private readonly string _downloadDir;
    private readonly CancellationTokenSource _cts = new();
    private UpdateInfo? _latest;
    private string _status = "Обновления ещё не проверялись";
    private bool _busy;
    private Task? _loop;

    public event Action<UpdateState>? StateChanged;

    public UpdateService(AgentConfig agent, object sync, string currentVersion, IUpdateSource source, IUpdateInstaller installer, Func<Task> shutdown, string? downloadDir = null)
    {
        _agent = agent;
        _sync = sync;
        _current = currentVersion;
        _source = source;
        _installer = installer;
        _shutdown = shutdown;
        _downloadDir = downloadDir ?? Path.Combine(Path.GetTempPath(), "DeckPanelUpdate");
    }

    public UpdateState GetState()
    {
        lock (_sync) return new UpdateState(_current, _latest?.Version, _latest is not null && IsNewer(_latest.Version, _current), _status, _latest?.Notes, _busy);
    }

    public void Start()
    {
        if (_loop is not null) return;
        _loop = Task.Run(async () =>
        {
            try { await Task.Delay(TimeSpan.FromSeconds(20), _cts.Token); } catch (OperationCanceledException) { return; }
            while (!_cts.IsCancellationRequested)
            {
                await CheckAsync(_cts.Token);
                int hours;
                lock (_sync) hours = Math.Max(1, _agent.Update.CheckHours);
                try { await Task.Delay(TimeSpan.FromHours(hours), _cts.Token); } catch (OperationCanceledException) { break; }
            }
        });
    }

    /// <summary>Проверка вручную или по таймеру. Возвращает состояние после проверки.</summary>
    public async Task<UpdateState> CheckAsync(CancellationToken ct = default)
    {
        UpdateConfig cfg;
        lock (_sync) { _agent.Update.Clamp(); cfg = _agent.Update; }
        if (!cfg.Enabled) { SetStatus("Проверка обновлений выключена"); return GetState(); }
        if (cfg.Repo.Length == 0) { SetStatus("Не указан репозиторий обновлений"); return GetState(); }
        if (cfg.Token.Length == 0) { SetStatus("Для приватного репозитория нужен токен только для чтения: update.token в config.json"); return GetState(); }

        SetBusy(true, "Проверка обновлений…");
        try
        {
            var (result, info) = await _source.GetLatestAsync(cfg, ct);
            switch (result)
            {
                case UpdateLookup.Found when info is not null:
                    lock (_sync) _latest = info;
                    SetBusy(false, IsNewer(info.Version, _current) ? $"Доступна версия {info.Version}" : "У вас последняя версия");
                    break;
                case UpdateLookup.NoReleases: SetBusy(false, "Релизов пока нет"); break;
                case UpdateLookup.NoAccess: SetBusy(false, "Нет доступа к релизам: проверьте токен (нужно право Contents: Read-only)"); break;
                default: SetBusy(false, "Не удалось проверить обновления (нет сети?)"); break;
            }
        }
        catch (OperationCanceledException) { SetBusy(false, _status); }
        catch (Exception ex) { SetBusy(false, $"Не удалось проверить обновления: {ex.Message}"); }
        return GetState();
    }

    /// <summary>Скачивает и запускает установщик, затем завершает агент. false, если обновления нет или идёт другая операция.</summary>
    public async Task<bool> InstallAsync(CancellationToken ct = default)
    {
        UpdateInfo info;
        UpdateConfig cfg;
        lock (_sync)
        {
            if (_busy || _latest is null || !IsNewer(_latest.Version, _current)) return false;
            info = _latest;
            cfg = _agent.Update;
        }

        SetBusy(true, $"Скачивание версии {info.Version}…");
        try
        {
            var path = await _source.DownloadAsync(cfg, info, _downloadDir, ct);
            SetBusy(true, "Установка: агент перезапустится");
            _installer.Install(path);
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Не удалось обновиться: {ex.Message}");
            return false;
        }
        await _shutdown();
        return true;
    }

    /// <summary>Версия b новее a (сравнение по числам; части сверх трёх и суффиксы игнорируются).</summary>
    public static bool IsNewer(string candidate, string current) => Compare(candidate, current) > 0;

    public static int Compare(string a, string b)
    {
        var pa = Parse(a);
        var pb = Parse(b);
        for (var i = 0; i < 3; i++)
            if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
        return 0;
    }

    private static int[] Parse(string v)
    {
        var parts = (v ?? "").Trim().TrimStart('v', 'V').Split('-', '+')[0].Split('.');
        var r = new int[3];
        for (var i = 0; i < 3 && i < parts.Length; i++) int.TryParse(parts[i], out r[i]);
        return r;
    }

    private void SetStatus(string status) => SetBusy(false, status);

    private void SetBusy(bool busy, string status)
    {
        bool changed;
        lock (_sync)
        {
            changed = _busy != busy || _status != status;
            _busy = busy;
            _status = status;
        }
        if (changed) StateChanged?.Invoke(GetState());
    }

    public void Dispose() => _cts.Cancel();
}
