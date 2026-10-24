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
    private readonly SinilinkClient? _sinilink;
    public NAudioBackend(SinilinkClient? sinilink = null) => _sinilink = sinilink;
    private readonly MMDeviceEnumerator _enumerator = new();
    private List<MMDevice> _renders = new();
    private MMDevice? _capture;
    private Dictionary<string, AudioSessionControl> _controls = new();
    private readonly Dictionary<int, (string Process, string Description)> _processCache = new();

    public string? DeviceName { get; private set; }

    public bool CanRouteApps => WindowsAppAudioRouting.IsAvailable;

    public OutputVolumeState? GetOutputVolume(string? deviceId = null)
    {
        if (_renders.Count == 0) return null;
        try
        {
            var device = deviceId is null ? _renders[0] : _renders.Find(d => d.ID == deviceId);
            if (device is null) return null;
            if (_sinilink?.Controls(device.ID, device.FriendlyName) == true) return _sinilink.GetVolume(device.ID);
            var volume = device.AudioEndpointVolume;
            return new OutputVolumeState(device.ID, volume.MasterVolumeLevelScalar, volume.Mute);
        }
        catch (COMException) { return null; }
    }

    public float? GetOutputPeak()
    {
        // GetSessions keeps the default multimedia endpoint first.
        if (_renders.Count == 0) return null;
        try { return _renders[0].AudioMeterInformation.MasterPeakValue; }
        catch (COMException) { return null; }
    }

    public bool SetAppOutput(IReadOnlyList<int> processIds, string? deviceId)
    {
        var ok = processIds.Count > 0;
        foreach (var pid in processIds) ok &= WindowsAppAudioRouting.Set(pid, deviceId);
        return ok;
    }

    /// <summary>
    /// Сессии на всех активных устройствах вывода, а не только на устройстве по умолчанию: приложение, которому назначено
    /// другое устройство, играет там и должно оставаться в списке. Устройство по умолчанию идёт первым.
    /// </summary>
    public IReadOnlyList<AudioSession> GetSessions()
    {
        var devices = new List<MMDevice>();
        MMDevice? defaultDevice = null;
        try { defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }
        catch (COMException) { /* нет устройства по умолчанию */ }

        if (defaultDevice is null)
        {
            // нет устройств вывода
            ReleaseRender();
            DeviceName = null;
            return Array.Empty<AudioSession>();
        }
        devices.Add(defaultDevice);

        try
        {
            var collection = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (var i = 0; i < collection.Count; i++)
            {
                var d = collection[i];
                if (d.ID == defaultDevice.ID) d.Dispose();
                else devices.Add(d);
            }
        }
        catch (COMException) { /* остальные устройства недоступны: останется устройство по умолчанию */ }

        var result = new List<AudioSession>();
        var controls = new Dictionary<string, AudioSessionControl>();

        foreach (var device in devices)
        {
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
                        // Системные звуки есть у каждого устройства: берём только устройство по умолчанию
                        if (isSystem && !ReferenceEquals(device, defaultDevice)) continue;
                        var (process, description) = isSystem ? ("SystemSounds", "Системные звуки") : Describe(pid);
                        var name = !string.IsNullOrWhiteSpace(control.DisplayName) && !control.DisplayName.StartsWith('@')
                            ? control.DisplayName
                            : description;

                        var volume = control.SimpleAudioVolume;
                        controls[id] = control;
                        result.Add(new AudioSession(
                            id, pid, process, name, isSystem,
                            control.State == AudioSessionState.AudioSessionStateActive,
                            volume.Volume, volume.Mute, device.ID));
                    }
                    catch (COMException) { /* сессия закрылась во время перечисления */ }
                }
            }
            catch (COMException)
            {
                // устройство исчезло между получением и перечислением: вернём то, что успели
            }
        }

        // Атомарная замена: старые объекты освобождаем только после того, как новые готовы.
        var old = _controls;
        _controls = controls;
        foreach (var c in old.Values) SafeDispose(c);
        var oldDevices = _renders;
        _renders = devices;
        foreach (var d in oldDevices) { try { d.Dispose(); } catch (Exception) { } }

        DeviceName = defaultDevice.FriendlyName;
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

                    var mapped = _sinilink?.Controls(d.ID, d.FriendlyName) == true ? _sinilink.GetVolume(d.ID) : new OutputVolumeState(d.ID, vol, muted);
                    list.Add(new AudioDeviceDef(
                        d.ID,
                        d.FriendlyName,
                        d.ID == defaultMultimediaId,
                        d.ID == defaultCommunicationsId,
                        "render",
                        mapped.Volume,
                        mapped.Muted,
                        mapped.VolumeAvailable,
                        mapped.VolumeSource));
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
            // Три роли: приложения и мессенджеры берут устройство связи (communications), а не «по умолчанию»
            var ok1 = WindowsPolicyConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
            var ok2 = WindowsPolicyConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            var ok3 = WindowsPolicyConfig.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            return ok1 || ok2 || ok3;
        }
        catch
        {
            return false;
        }
    }

    public void SetDeviceVolume(string deviceId, float? volume, bool? muted)
    {
        if (_sinilink?.Controls(deviceId, _renders.Find(r => r.ID == deviceId)?.FriendlyName) == true)
        {
            _sinilink.SetVolume(volume, muted);
            return;
        }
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
        foreach (var d in _renders) { try { d.Dispose(); } catch (Exception) { } }
        _renders = new();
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
