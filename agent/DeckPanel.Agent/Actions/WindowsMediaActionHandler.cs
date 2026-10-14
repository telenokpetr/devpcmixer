using System.Runtime.InteropServices;
using Windows.Media.Control;
using DeckPanel.Core.Actions;

namespace DeckPanel.Agent.Actions;

/// <summary>
/// Обработчик управления мультимедиа через Windows System Media Transport Controls (SMTC).
/// Поддерживает Spotify, Chrome/YouTube, Firefox, VLC, Yandex Music и любые плееры без платных API.
/// При отсутствии активной WinRT-сессии переключается на аппаратные клавиши клавиатуры (VK_MEDIA_*).
/// </summary>
public sealed class WindowsMediaActionHandler : IActionHandler
{
    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
    private const byte VK_MEDIA_PREV_TRACK = 0xB1;
    private const byte VK_MEDIA_STOP = 0xB2;
    private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private readonly ActionsService _service;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private CancellationTokenSource? _cts;

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor(
            "media.play_pause",
            "Воспроизведение / Пауза",
            ActionCategories.Media,
            "⏯",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "media.next",
            "Следующий трек",
            ActionCategories.Media,
            "⏭",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "media.prev",
            "Предыдущий трек",
            ActionCategories.Media,
            "⏮",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "media.stop",
            "Остановить воспроизведение",
            ActionCategories.Media,
            "⏹",
            Array.Empty<ActionParamDef>()),
    };

    public WindowsMediaActionHandler(ActionsService service)
    {
        _service = service;
        _cts = new CancellationTokenSource();
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager is not null)
            {
                _manager.CurrentSessionChanged += OnSessionChanged;
                UpdateCurrentSession();
            }
        }
        catch { /* SMTC недоступен */ }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        UpdateCurrentSession();
    }

    private void UpdateCurrentSession()
    {
        try
        {
            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }

            _currentSession = _manager?.GetCurrentSession();

            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
                _ = RefreshMediaInfoAsync();
            }
            else
            {
                _service.UpdateMediaState(null);
            }
        }
        catch { /* ignore */ }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        _ = RefreshMediaInfoAsync();
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        _ = RefreshMediaInfoAsync();
    }

    private async Task RefreshMediaInfoAsync()
    {
        try
        {
            if (_currentSession is null)
            {
                _service.UpdateMediaState(null);
                return;
            }

            var props = await _currentSession.TryGetMediaPropertiesAsync();
            var playback = _currentSession.GetPlaybackInfo();

            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var mediaState = new MediaState(
                IsPlaying: isPlaying,
                Title: props?.Title ?? "",
                Artist: props?.Artist ?? "",
                Album: props?.AlbumTitle ?? "");

            _service.UpdateMediaState(mediaState);
        }
        catch
        {
            _service.UpdateMediaState(null);
        }
    }

    public async Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        try
        {
            var session = _currentSession ?? _manager?.GetCurrentSession();

            switch (actionType)
            {
                case "media.play_pause":
                {
                    if (session is not null && await session.TryTogglePlayPauseAsync())
                    {
                        _ = RefreshMediaInfoAsync();
                        return new ActionResult(true);
                    }
                    SendKey(VK_MEDIA_PLAY_PAUSE);
                    return new ActionResult(true);
                }

                case "media.next":
                {
                    if (session is not null && await session.TrySkipNextAsync())
                    {
                        _ = RefreshMediaInfoAsync();
                        return new ActionResult(true);
                    }
                    SendKey(VK_MEDIA_NEXT_TRACK);
                    return new ActionResult(true);
                }

                case "media.prev":
                {
                    if (session is not null && await session.TrySkipPreviousAsync())
                    {
                        _ = RefreshMediaInfoAsync();
                        return new ActionResult(true);
                    }
                    SendKey(VK_MEDIA_PREV_TRACK);
                    return new ActionResult(true);
                }

                case "media.stop":
                {
                    if (session is not null && await session.TryStopAsync())
                    {
                        _ = RefreshMediaInfoAsync();
                        return new ActionResult(true);
                    }
                    SendKey(VK_MEDIA_STOP);
                    return new ActionResult(true);
                }

                default:
                    return new ActionResult(false, $"Неизвестное медиа-действие: {actionType}");
            }
        }
        catch (Exception ex)
        {
            return new ActionResult(false, ex.Message);
        }
    }

    private static void SendKey(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        Thread.Sleep(10);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnSessionChanged;
        }
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
        }
    }
}
