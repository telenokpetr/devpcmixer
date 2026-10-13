using DeckPanel.Core.Config;
using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Core.State;

/// <summary>
/// Единственный владелец конфига во время работы. Все изменения идут через него,
/// он сохраняет файл и поднимает событие <see cref="Changed"/> для рассылки панелям.
/// </summary>
public sealed class AgentState
{
    private readonly object _lock = new();
    private readonly ConfigStore _store;

    public AgentConfig Config { get; }
    public string Version { get; }
    public string ConfigPath => _store.Path;

    /// <summary>Общий замок конфига. Другие сервисы (микшер) меняют свои разделы конфига под ним, чтобы сохранение не гонялось с записью.</summary>
    public object SyncRoot => _lock;

    public event Action<StateMessage>? Changed;

    public AgentState(ConfigStore store, AgentConfig config, string version)
    {
        _store = store;
        Config = config;
        Version = version;
    }

    public Profile ActiveProfile
    {
        get { lock (_lock) return Config.Profiles.First(p => p.Id == Config.ActiveProfileId); }
    }

    public Page ActivePage
    {
        get
        {
            lock (_lock)
            {
                var p = ActiveProfile;
                return p.Pages.First(pg => pg.Id == p.ActivePageId);
            }
        }
    }

    public StateMessage CurrentState()
    {
        lock (_lock) return new StateMessage(Config.ActiveProfileId, ActiveProfile.ActivePageId);
    }

    public SnapshotMessage Snapshot()
    {
        lock (_lock)
        {
            return new SnapshotMessage(
                new AgentInfo(Config.AgentName, Version, Config.Port),
                Config.Profiles,
                Channels.All,
                Config.ActiveProfileId,
                ActiveProfile.ActivePageId);
        }
    }

    public bool SetPage(string pageId)
    {
        lock (_lock)
        {
            var profile = ActiveProfile;
            if (profile.Pages.All(p => p.Id != pageId)) return false;
            if (profile.ActivePageId == pageId) return true;
            profile.ActivePageId = pageId;
            Persist();
        }
        RaiseChanged();
        return true;
    }

    public bool SetProfile(string profileId)
    {
        lock (_lock)
        {
            if (Config.Profiles.All(p => p.Id != profileId)) return false;
            if (Config.ActiveProfileId == profileId) return true;
            Config.ActiveProfileId = profileId;
            Persist();
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Сохраняет конфиг после внешних изменений (например, сопряжения).</summary>
    public void Persist()
    {
        lock (_lock) _store.Save(Config);
    }

    private void RaiseChanged() => Changed?.Invoke(CurrentState());
}
