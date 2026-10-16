namespace DeckPanel.Core.Updates;

/// <summary>
/// Автообновление. Релизы лежат в приватном репозитории GitHub, поэтому для проверки нужен токен только для чтения
/// (fine-grained, право Contents: Read-only на этот репозиторий). Токен хранится в config.json и в панели не показывается.
/// </summary>
public sealed class UpdateConfig
{
    public bool Enabled { get; set; } = true;
    public string Repo { get; set; } = "telenokpetr/devpcmixer";
    public string Token { get; set; } = "";
    public int CheckHours { get; set; } = 6;

    public void Clamp()
    {
        CheckHours = Math.Clamp(CheckHours, 1, 168);
        Repo = (Repo ?? "").Trim();
        Token = (Token ?? "").Trim();
    }
}

/// <summary>Найденный релиз: версия, имя и адрес файла установщика (API GitHub), размер и описание.</summary>
public sealed record UpdateInfo(string Version, string AssetName, string AssetUrl, long Size, string Notes);

/// <summary>Состояние для панели. Токен сюда не попадает.</summary>
public sealed record UpdateState(string Current, string? Latest, bool Available, string Status, string? Notes, bool Busy);

public enum UpdateLookup { Found, NoReleases, NoAccess, Failed }

public interface IUpdateSource
{
    Task<(UpdateLookup Result, UpdateInfo? Info)> GetLatestAsync(UpdateConfig config, CancellationToken ct);

    /// <summary>Скачивает установщик в папку и возвращает путь к файлу.</summary>
    Task<string> DownloadAsync(UpdateConfig config, UpdateInfo info, string directory, CancellationToken ct);
}

public interface IUpdateInstaller
{
    /// <summary>Запускает установщик в тихом режиме и после него снова открывает агент. Вызывающий затем завершает работу агента.</summary>
    void Install(string installerPath);
}
