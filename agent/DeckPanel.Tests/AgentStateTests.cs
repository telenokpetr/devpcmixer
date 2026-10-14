using DeckPanel.Core.Config;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.State;

namespace DeckPanel.Tests;

public class AgentStateTests
{
    private static AgentState NewState()
    {
        var path = Path.Combine(Path.GetTempPath(), "deckpanel-tests", Guid.NewGuid().ToString("N"), "config.json");
        var store = new ConfigStore(path);
        return new AgentState(store, store.LoadOrCreate(), "0.0.1");
    }

    [Fact]
    public void SetPage_switches_and_raises_changed()
    {
        var state = NewState();
        StateMessage? seen = null;
        state.Changed += s => seen = s;
        var target = state.ActiveProfile.Pages[1].Id;

        Assert.True(state.SetPage(target));

        Assert.Equal(target, state.ActivePage.Id);
        Assert.NotNull(seen);
        Assert.Equal(target, seen!.ActivePageId);
    }

    [Fact]
    public void SetPage_unknown_id_returns_false()
    {
        var state = NewState();
        Assert.False(state.SetPage("missing"));
    }

    [Fact]
    public void Snapshot_serializes_with_type_and_camel_case()
    {
        var state = NewState();
        var json = ProtocolJson.Serialize(state.Snapshot());

        Assert.Contains("\"type\":\"snapshot\"", json);
        Assert.Contains("\"activePageId\"", json);
        Assert.DoesNotContain("tokenHash", json);
    }

    [Fact]
    public void CreateProfile_CreatesAndSwitchesActive()
    {
        var state = NewState();
        SnapshotMessage? snap = null;
        state.SnapshotChanged += s => snap = s;

        var p = state.CreateProfile("Стриминг");
        Assert.NotNull(p);
        Assert.Equal("Стриминг", p!.Name);
        Assert.Equal(p.Id, state.Config.ActiveProfileId);
        Assert.NotNull(snap);
        Assert.Equal(2, state.Config.Profiles.Count);
    }

    [Fact]
    public void CreateProfile_Max12LimitEnforced()
    {
        var state = NewState();
        while (state.Config.Profiles.Count < 12)
        {
            Assert.NotNull(state.CreateProfile());
        }
        Assert.Equal(12, state.Config.Profiles.Count);
        Assert.Null(state.CreateProfile("13-й профиль"));
    }

    [Fact]
    public void DuplicateProfile_ClonesPagesAndActions()
    {
        var state = NewState();
        var orig = state.ActiveProfile;
        orig.Pages[0].Actions[0].ActionType = "media.play_pause";
        orig.Pages[0].Actions[0].Name = "Тест";

        var dup = state.DuplicateProfile(orig.Id);
        Assert.NotNull(dup);
        Assert.NotEqual(orig.Id, dup!.Id);
        Assert.Equal($"{orig.Name} (копия)", dup.Name);
        Assert.Equal(orig.Pages.Count, dup.Pages.Count);
        Assert.Equal("media.play_pause", dup.Pages[0].Actions[0].ActionType);
        Assert.Equal("Тест", dup.Pages[0].Actions[0].Name);
    }

    [Fact]
    public void RenameProfile_UpdatesName()
    {
        var state = NewState();
        var p = state.ActiveProfile;
        Assert.True(state.RenameProfile(p.Id, "Новое имя"));
        Assert.Equal("Новое имя", state.ActiveProfile.Name);
        Assert.False(state.RenameProfile("missing", "Любое"));
    }

    [Fact]
    public void DeleteProfile_SwitchesActiveAndPreventsDeletingLast()
    {
        var state = NewState();
        var p1 = state.ActiveProfile;
        Assert.False(state.DeleteProfile(p1.Id)); // нельзя удалить единственный

        var p2 = state.CreateProfile("Второй");
        Assert.NotNull(p2);
        Assert.Equal(p2!.Id, state.Config.ActiveProfileId);

        // удаляем активный p2 -> активным должен стать p1
        Assert.True(state.DeleteProfile(p2.Id));
        Assert.Equal(p1.Id, state.Config.ActiveProfileId);
        Assert.Single(state.Config.Profiles);
    }

    [Fact]
    public void CreatePage_CreatesAndSwitchesActive_Max8LimitEnforced()
    {
        var state = NewState();
        var prof = state.ActiveProfile;
        Assert.Equal(2, prof.Pages.Count);

        var p3 = state.CreatePage(prof.Id, "Спец");
        Assert.NotNull(p3);
        Assert.Equal("Спец", p3!.Name);
        Assert.Equal(p3.Id, prof.ActivePageId);
        Assert.Equal(3, prof.Pages.Count);

        while (prof.Pages.Count < 8)
        {
            Assert.NotNull(state.CreatePage(prof.Id));
        }
        Assert.Null(state.CreatePage(prof.Id, "9-я"));
    }

    [Fact]
    public void RenameAndDeletePage_WorksAndPreventsDeletingLast()
    {
        var state = NewState();
        var prof = state.ActiveProfile;
        var pg1 = prof.Pages[0];
        var pg2 = prof.Pages[1];

        Assert.True(state.RenamePage(pg1.Id, "Главная"));
        Assert.Equal("Главная", prof.Pages[0].Name);

        Assert.True(state.DeletePage(pg2.Id));
        Assert.Single(prof.Pages);
        Assert.False(state.DeletePage(pg1.Id)); // нельзя удалить последнюю оставшуюся страницу
    }

    [Fact]
    public void MovePage_ReordersCorrectly()
    {
        var state = NewState();
        var prof = state.ActiveProfile;
        var p1 = prof.Pages[0].Id;
        var p2 = prof.Pages[1].Id;

        Assert.True(state.MovePage(p1, +1));
        Assert.Equal(p2, prof.Pages[0].Id);
        Assert.Equal(p1, prof.Pages[1].Id);

        Assert.False(state.MovePage(p1, +1)); // уже последняя
    }

    [Fact]
    public void SetTrackSlot_modifies_and_persists_track_slot()
    {
        var state = NewState();
        var prof = state.ActiveProfile;
        var pg = prof.Pages[0];

        SnapshotMessage? snap = null;
        state.SnapshotChanged += s => snap = s;

        Assert.True(state.SetTrackSlot(pg.Id, 1, "metric:gpu.temp", "GPU Temp", "🔥", "#ef4444"));

        var slot = pg.Tracks.FirstOrDefault(t => t.Index == 1);
        Assert.NotNull(slot);
        Assert.Equal("metric:gpu.temp", slot.Channel);
        Assert.Equal("GPU Temp", slot.Name);
        Assert.Equal("🔥", slot.Icon);
        Assert.Equal("#ef4444", slot.Color);
        Assert.NotNull(snap);
    }
}
