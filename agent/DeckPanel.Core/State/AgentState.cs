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
    public event Action<SnapshotMessage>? SnapshotChanged;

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

    public Profile? CreateProfile(string? name = null, string? copyFromProfileId = null)
    {
        Profile p;
        lock (_lock)
        {
            if (Config.Profiles.Count >= 12) return null;

            p = new Profile
            {
                Name = string.IsNullOrWhiteSpace(name) ? $"Профиль {Config.Profiles.Count + 1}" : name.Trim()
            };

            var source = !string.IsNullOrEmpty(copyFromProfileId)
                ? Config.Profiles.FirstOrDefault(x => x.Id == copyFromProfileId)
                : null;

            if (source is not null)
            {
                foreach (var srcPg in source.Pages)
                {
                    var newPg = new Page { Name = srcPg.Name };
                    foreach (var t in srcPg.Tracks)
                        newPg.Tracks.Add(new TrackSlot { Index = t.Index, Channel = t.Channel, Name = t.Name, Icon = t.Icon, Color = t.Color });
                    foreach (var a in srcPg.Actions)
                        newPg.Actions.Add(new ActionSlot { Index = a.Index, ActionType = a.ActionType, Name = a.Name, Icon = a.Icon, Params = new Dictionary<string, string>(a.Params) });
                    p.Pages.Add(newPg);
                }
                p.ActivePageId = p.Pages.Count > 0 ? p.Pages[0].Id : "";
            }
            else
            {
                p.Pages.Add(ConfigStore.CreatePage("Страница 1", new (string?, string, string)[]
                {
                    (Channels.Game, "Game", "🎮"),
                    (Channels.Chat, "Chat", "💬"),
                    (Channels.Music, "Music", "🎵"),
                    (Channels.System, "System", "🪟"),
                }));
                p.Pages.Add(ConfigStore.CreatePage("Страница 2", new (string?, string, string)[]
                {
                    (Channels.Microphone, "Mic", "🎙"),
                    (Channels.Aux, "Aux", "🔌"),
                }));
                p.ActivePageId = p.Pages[0].Id;
            }

            Config.Profiles.Add(p);
            Config.ActiveProfileId = p.Id;
            Persist();
        }

        RaiseSnapshotChanged();
        RaiseChanged();
        return p;
    }

    public Profile? DuplicateProfile(string profileId, string? name = null)
    {
        lock (_lock)
        {
            var src = Config.Profiles.FirstOrDefault(p => p.Id == profileId);
            if (src is null) return null;
            var newName = string.IsNullOrWhiteSpace(name) ? $"{src.Name} (копия)" : name.Trim();
            return CreateProfile(newName, profileId);
        }
    }

    public bool RenameProfile(string profileId, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        lock (_lock)
        {
            var p = Config.Profiles.FirstOrDefault(x => x.Id == profileId);
            if (p is null) return false;
            p.Name = newName.Trim();
            Persist();
        }

        RaiseSnapshotChanged();
        return true;
    }

    public bool DeleteProfile(string profileId)
    {
        lock (_lock)
        {
            if (Config.Profiles.Count <= 1) return false;
            var p = Config.Profiles.FirstOrDefault(x => x.Id == profileId);
            if (p is null) return false;

            Config.Profiles.Remove(p);
            if (Config.ActiveProfileId == profileId)
                Config.ActiveProfileId = Config.Profiles[0].Id;

            Persist();
        }

        RaiseSnapshotChanged();
        RaiseChanged();
        return true;
    }

    public Page? CreatePage(string? profileId = null, string? name = null)
    {
        Page newPage;
        lock (_lock)
        {
            var targetProfId = profileId ?? Config.ActiveProfileId;
            var prof = Config.Profiles.FirstOrDefault(p => p.Id == targetProfId);
            if (prof is null || prof.Pages.Count >= 8) return null;

            var pgName = string.IsNullOrWhiteSpace(name) ? $"Страница {prof.Pages.Count + 1}" : name.Trim();
            newPage = ConfigStore.CreatePage(pgName, new (string?, string, string)[]
            {
                (Channels.Game, "Game", "🎮"),
                (Channels.Chat, "Chat", "💬"),
                (Channels.Music, "Music", "🎵"),
                (Channels.System, "System", "🪟"),
            });

            prof.Pages.Add(newPage);
            prof.ActivePageId = newPage.Id;
            Persist();
        }

        RaiseSnapshotChanged();
        RaiseChanged();
        return newPage;
    }

    public bool RenamePage(string pageId, string newName, string? profileId = null)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        lock (_lock)
        {
            var (prof, pg) = FindPage(pageId, profileId);
            if (pg is null) return false;

            pg.Name = newName.Trim();
            Persist();
        }

        RaiseSnapshotChanged();
        return true;
    }

    public bool DeletePage(string pageId, string? profileId = null)
    {
        lock (_lock)
        {
            var (prof, pg) = FindPage(pageId, profileId);
            if (prof is null || pg is null || prof.Pages.Count <= 1) return false;

            prof.Pages.Remove(pg);
            if (prof.ActivePageId == pageId)
                prof.ActivePageId = prof.Pages[0].Id;

            Persist();
        }

        RaiseSnapshotChanged();
        RaiseChanged();
        return true;
    }

    public bool MovePage(string pageId, int delta, string? profileId = null)
    {
        lock (_lock)
        {
            var (prof, pg) = FindPage(pageId, profileId);
            if (prof is null || pg is null) return false;

            var idx = prof.Pages.IndexOf(pg);
            var newIdx = idx + delta;
            if (newIdx < 0 || newIdx >= prof.Pages.Count) return false;

            prof.Pages.RemoveAt(idx);
            prof.Pages.Insert(newIdx, pg);
            Persist();
        }

        RaiseSnapshotChanged();
        return true;
    }

    public bool SetTrackSlot(
        string pageId,
        int index,
        string? channel,
        string name,
        string icon,
        string color,
        string? profileId = null)
    {
        lock (_lock)
        {
            var (_, pg) = FindPage(pageId, profileId);
            if (pg is null) return false;

            var slot = pg.Tracks.FirstOrDefault(t => t.Index == index);
            if (slot is null)
            {
                slot = new TrackSlot { Index = index };
                pg.Tracks.Add(slot);
            }

            slot.Channel = channel;
            slot.Name = name;
            slot.Icon = icon;
            slot.Color = color;
            Persist();
        }

        RaiseSnapshotChanged();
        return true;
    }

    private (Profile? Profile, Page? Page) FindPage(string pageId, string? profileId)
    {
        if (!string.IsNullOrEmpty(profileId))
        {
            var p = Config.Profiles.FirstOrDefault(x => x.Id == profileId);
            return (p, p?.Pages.FirstOrDefault(x => x.Id == pageId));
        }

        foreach (var p in Config.Profiles)
        {
            var pg = p.Pages.FirstOrDefault(x => x.Id == pageId);
            if (pg != null) return (p, pg);
        }

        return (null, null);
    }

    /// <summary>Сохраняет конфиг после внешних изменений (например, сопряжения).</summary>
    public void Persist()
    {
        lock (_lock) _store.Save(Config);
    }

    private void RaiseChanged() => Changed?.Invoke(CurrentState());
    private void RaiseSnapshotChanged() => SnapshotChanged?.Invoke(Snapshot());
}
