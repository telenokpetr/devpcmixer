using System.Text.Json;
using System.Text.Json.Serialization;
using DeckPanel.Core.Models;

namespace DeckPanel.Core.Config;

/// <summary>Загрузка и сохранение конфига. Запись атомарная: во временный файл, затем замена.</summary>
public sealed class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Path { get; }

    public ConfigStore(string path) => Path = path;

    public static string DefaultPath()
    {
        var dir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeckPanel");
        return System.IO.Path.Combine(dir, "config.json");
    }

    public AgentConfig LoadOrCreate()
    {
        if (File.Exists(Path))
        {
            var json = File.ReadAllText(Path);
            var cfg = JsonSerializer.Deserialize<AgentConfig>(json, JsonOptions);
            if (cfg is not null)
            {
                Normalize(cfg);
                return cfg;
            }
        }

        var fresh = CreateDefault();
        Save(fresh);
        return fresh;
    }

    public void Save(AgentConfig config)
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, JsonOptions));
        File.Move(tmp, Path, overwrite: true);
    }

    /// <summary>Конфиг по умолчанию: один профиль, две страницы по 4 трека и 4 действия, как у Stream 200 XLR.</summary>
    public static AgentConfig CreateDefault()
    {
        var profile = new Profile { Name = "По умолчанию" };
        profile.Pages.Add(CreatePage("Страница 1", new (string?, string, string)[]
        {
            (Channels.Game, "Game", "🎮"),
            (Channels.Chat, "Chat", "💬"),
            (Channels.Music, "Music", "🎵"),
            (Channels.System, "System", "🪟"),
        }));
        profile.Pages.Add(CreatePage("Страница 2", new (string?, string, string)[]
        {
            (Channels.Microphone, "Mic", "🎙"),
            (Channels.Aux, "Aux", "🔌"),
        }));
        profile.ActivePageId = profile.Pages[0].Id;

        var cfg = new AgentConfig();
        cfg.Profiles.Add(profile);
        cfg.ActiveProfileId = profile.Id;
        return cfg;
    }

    public static Page CreatePage(string name, IReadOnlyList<(string? channel, string title, string icon)> tracks,
        int trackSlots = 4, int actionSlots = 4)
    {
        var page = new Page { Name = name };
        for (var i = 0; i < trackSlots; i++)
        {
            var t = i < tracks.Count ? tracks[i] : (null, "", "");
            page.Tracks.Add(new TrackSlot { Index = i, Channel = t.channel, Name = t.title, Icon = t.icon });
        }
        for (var i = 0; i < actionSlots; i++)
            page.Actions.Add(new ActionSlot { Index = i });
        return page;
    }

    /// <summary>Чинит ссылки на активный профиль и страницу, если файл правили руками.</summary>
    public static void Normalize(AgentConfig cfg)
    {
        cfg.Screensaver ??= new();
        cfg.Internet ??= new();
        if (cfg.Profiles.Count == 0)
            cfg.Profiles.Add(CreateDefault().Profiles[0]);

        if (cfg.Profiles.All(p => p.Id != cfg.ActiveProfileId))
            cfg.ActiveProfileId = cfg.Profiles[0].Id;

        foreach (var p in cfg.Profiles)
        {
            if (p.Pages.Count == 0)
                p.Pages.Add(CreatePage("Страница 1", Array.Empty<(string?, string, string)>()));
            if (p.Pages.All(pg => pg.Id != p.ActivePageId))
                p.ActivePageId = p.Pages[0].Id;
        }
    }
}
