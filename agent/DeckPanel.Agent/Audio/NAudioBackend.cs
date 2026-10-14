using System.Diagnostics;
using System.Runtime.InteropServices;
using DeckPanel.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DeckPanel.Agent.Audio;

/// <summary>
/// Звуковой бэкенд на Windows Core Audio (через NAudio). Работает с устройством вывода и микрофоном по умолчанию.
/// Создаётся и используется в одном потоке (потоке микшера), COM-объекты привязаны к его апартаменту.
/// </summary>
public sealed class NAudioBackend : IAudioBackend
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _render;
    private MMDevice? _capture;
    private Dictionary<string, AudioSessionControl> _controls = new();
    private readonly Dictionary<int, (string Process, string Description)> _processCache = new();

    public string? DeviceName { get; private set; }

    public IReadOnlyList<AudioSession> GetSessions()
    {
        MMDevice? device;
        try
        {
            device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch (COMException)
        {
            // нет устройств вывода
            ReleaseRender();
            DeviceName = null;
            return Array.Empty<AudioSession>();
        }

        var result = new List<AudioSession>();
        var controls = new Dictionary<string, AudioSessionControl>();

        try
        {
            var manager = device.AudioSessionManager;
            manager.RefreshSessions();
            var sessions = manager.Sessions;

            for (var i = 0; i < sessions.Count; i++)
            {
                var control = sessions[i];
                try
                {
                    if (control.State == AudioSessionState.AudioSessionStateExpired) continue;

                    var id = control.GetSessionInstanceIdentifier;
                    if (string.IsNullOrEmpty(id) || controls.ContainsKey(id)) continue;

                    var pid = (int)control.GetProcessID;
                    var isSystem = control.IsSystemSoundsSession;
                    var (process, description) = isSystem ? ("SystemSounds", "Системные звуки") : Describe(pid);
                    var name = !string.IsNullOrWhiteSpace(control.DisplayName) && !control.DisplayName.StartsWith('@')
                        ? control.DisplayName
                        : description;

                    var volume = control.SimpleAudioVolume;
                    controls[id] = control;
                    result.Add(new AudioSession(
                        id, pid, process, name, isSystem,
                        control.State == AudioSessionState.AudioSessionStateActive,
                        volume.Volume, volume.Mute));
                }
                catch (COMException) { /* сессия закрылась во время перечисления */ }
            }
        }
        catch (COMException)
        {
            // устройство исчезло между получением и перечислением: вернём то, что успели
        }

        // Атомарная замена: старые объекты освобождаем только после того, как новые готовы.
        var old = _controls;
        _controls = controls;
        foreach (var c in old.Values) SafeDispose(c);
        if (!ReferenceEquals(device, _render)) { _render?.Dispose(); _render = device; }
        else device.Dispose();

        DeviceName = _render?.FriendlyName;
        return result;
    }

    public void SetSession(string sessionId, float? volume, bool? muted)
    {
        if (!_controls.TryGetValue(sessionId, out var control)) return;
        var v = control.SimpleAudioVolume;
        if (volume is { } vol) v.Volume = Math.Clamp(vol, 0f, 1f);
        if (muted is { } m) v.Mute = m;
    }

    public float GetPeak(string sessionId)
    {
        if (!_controls.TryGetValue(sessionId, out var control)) return 0;
        try { return control.AudioMeterInformation.MasterPeakValue; }
        catch (COMException) { return 0; }
    }

    public MicState? GetMic()
    {
        try
        {
            _capture?.Dispose();
            _capture = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            var vol = _capture.AudioEndpointVolume;
            return new MicState(vol.MasterVolumeLevelScalar, vol.Mute);
        }
        catch (COMException)
        {
            _capture = null;
            return null;
        }
    }

    public void SetMic(float? volume, bool? muted)
    {
        if (_capture is null) return;
        var vol = _capture.AudioEndpointVolume;
        if (volume is { } v) vol.MasterVolumeLevelScalar = Math.Clamp(v, 0f, 1f);
        if (muted is { } m) vol.Mute = m;
    }

    public float GetMicPeak()
    {
        if (_capture is null) return 0;
        try { return _capture.AudioMeterInformation.MasterPeakValue; }
        catch (COMException) { return 0; }
    }

    public IReadOnlyList<AudioDeviceDef> GetDevices()
    {
        var list = new List<AudioDeviceDef>();
        string? defaultMultimediaId = null;
        string? defaultCommunicationsId = null;

        try
        {
            using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            defaultMultimediaId = def.ID;
        }
        catch (COMException) { }

        try
        {
            using var defComm = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications);
            defaultCommunicationsId = defComm.ID;
        }
        catch (COMException) { }

        try
        {
            var collection = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (var i = 0; i < collection.Count; i++)
            {
                var d = collection[i];
                try
                {
                    float vol = 1.0f;
                    bool muted = false;
                    try
                    {
                        vol = d.AudioEndpointVolume.MasterVolumeLevelScalar;
                        muted = d.AudioEndpointVolume.Mute;
                    }
                    catch (COMException) { }

                    list.Add(new AudioDeviceDef(
                        d.ID,
                        d.FriendlyName,
                        d.ID == defaultMultimediaId,
                        d.ID == defaultCommunicationsId,
                        "render",
                        vol,
                        muted));
                }
                finally
                {
                    d.Dispose();
                }
            }
        }
        catch (COMException) { }

        return list;
    }

    public bool SetDefaultDevice(string deviceId)
    {
        try
        {
            var ok1 = WindowsPolicyConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
            var ok2 = WindowsPolicyConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            return ok1 || ok2;
        }
        catch
        {
            return false;
        }
    }

    public void SetDeviceVolume(string deviceId, float? volume, bool? muted)
    {
        try
        {
            var device = _enumerator.GetDevice(deviceId);
            if (device is null) return;
            try
            {
                var ep = device.AudioEndpointVolume;
                if (volume is { } v) ep.MasterVolumeLevelScalar = Math.Clamp(v, 0f, 1f);
                if (muted is { } m) ep.Mute = m;
            }
            finally
            {
                device.Dispose();
            }
        }
        catch (COMException) { }
    }

    /// <summary>Имя процесса и понятное название приложения. Кэшируется: чтение версии файла не бесплатно.</summary>
    private (string Process, string Description) Describe(int pid)
    {
        if (_processCache.TryGetValue(pid, out var cached)) return cached;

        string process, description;
        try
        {
            using var p = Process.GetProcessById(pid);
            process = p.ProcessName;
            description = process;
            try
            {
                var fileDescription = p.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(fileDescription)) description = fileDescription.Trim();
            }
            catch (Exception) { /* нет доступа к модулям процесса с повышенными правами */ }
        }
        catch (ArgumentException)
        {
            process = description = $"pid{pid}";
        }

        if (_processCache.Count > 512) _processCache.Clear();
        return _processCache[pid] = (process, description);
    }

    private void ReleaseRender()
    {
        foreach (var c in _controls.Values) SafeDispose(c);
        _controls = new();
        _render?.Dispose();
        _render = null;
    }

    private static void SafeDispose(IDisposable d)
    {
        try { d.Dispose(); }
        catch (COMException) { }
    }

    public void Dispose()
    {
        ReleaseRender();
        _capture?.Dispose();
        _enumerator.Dispose();
    }
}
