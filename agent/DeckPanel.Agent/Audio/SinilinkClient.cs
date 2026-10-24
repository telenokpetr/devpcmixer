using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using DeckPanel.Core.Audio;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace DeckPanel.Agent.Audio;

/// <summary>Optional, explicitly bound Sinilink BLE control link; never changes Windows master volume.</summary>
public sealed class SinilinkClient : IDisposable
{
    private sealed record Binding(ulong BluetoothAddress, string OutputDeviceId, string? OutputDeviceName = null);
    private readonly Binding? _binding;
    private readonly ILogger<SinilinkClient> _log;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _sync = new();
    private Task? _task;
    private int? _volume;
    private int _lastNonzero = 1;
    private int _pending = -1;
    private bool _connected;
    private long _lastStatus;
    private static readonly Guid ServiceId = new("0000ae00-0000-1000-8000-00805f9b34fb");
    private static readonly Guid NotifyId = new("0000ae04-0000-1000-8000-00805f9b34fb");
    private static readonly Guid WriteId = new("0000ae10-0000-1000-8000-00805f9b34fb");

    public SinilinkClient(string bindingPath, ILogger<SinilinkClient> log)
    {
        _log = log;
        if (!File.Exists(bindingPath)) return;
        try
        {
            var binding = JsonSerializer.Deserialize<Binding>(File.ReadAllText(bindingPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (binding is { BluetoothAddress: > 0 and <= 0xffffffffffff } && !string.IsNullOrWhiteSpace(binding.OutputDeviceId)) _binding = binding;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { _log.LogWarning("Sinilink: не удалось прочитать привязку устройства"); }
    }

    /// <summary>
    /// Крутилка управляет устройством с привязанным идентификатором. Windows создаёт для Bluetooth-звука новый идентификатор при каждом
    /// повторном сопряжении, поэтому дополнительно сопоставляем по имени (OutputDeviceName, например «XinYi»).
    /// </summary>
    public bool Controls(string id, string? name = null) =>
        _binding is { } b && (b.OutputDeviceId == id ||
            (!string.IsNullOrWhiteSpace(b.OutputDeviceName) && name?.Contains(b.OutputDeviceName, StringComparison.OrdinalIgnoreCase) == true));

    public OutputVolumeState GetVolume(string id)
    {
        lock (_sync)
        {
            var available = _connected && _volume.HasValue && Environment.TickCount64 - _lastStatus < 3000;
            var scalar = (_volume ?? 0) / (float)SinilinkProtocol.MaximumVolume;
            return new OutputVolumeState(id, scalar, _volume == 0, available, "sinilink");
        }
    }

    public void SetVolume(float? scalar, bool? muted)
    {
        lock (_sync)
        {
            if (!_connected || !_volume.HasValue || Environment.TickCount64 - _lastStatus >= 3000) return;
            var value = scalar.HasValue ? SinilinkProtocol.ToNative(scalar.Value) : _pending >= 0 ? _pending : _volume.Value;
            if (muted == true)
            {
                if (value > 0) _lastNonzero = value;
                value = 0;
            }
            else if (muted == false && value == 0) value = _lastNonzero;
            _pending = value;
        }
    }

    public void Start()
    {
        if (_binding is not null && _task is null) _task = Task.Run(() => Run(_stop.Token));
    }

    private async Task Run(CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            var connectedBefore = false;
            try { await ConnectAndPoll(ct, () => connectedBefore = true); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                if (connectedBefore) failures = 0;                      // связь была и оборвалась: считаем новый обрыв
                failures++;
                // Одно предупреждение на обрыв и напоминание раз в полчаса: недоступная крутилка не должна засорять журнал
                if (failures == 1) _log.LogWarning("Sinilink: связь недоступна ({Reason}: {Message}). Повторяю с растущей паузой до минуты", ex.GetType().Name, ex.Message);
                else if (failures % 30 == 0) _log.LogWarning("Sinilink: связи по-прежнему нет ({Failures} попыток). Выключите и включите крутилку или заново подключите её в Windows", failures);
                else _log.LogDebug("Sinilink: попытка {Failures} не удалась ({Reason})", failures, ex.GetType().Name);
            }
            lock (_sync) { _connected = false; _pending = -1; }
            try { await Task.Delay(ReconnectBackoff.Delay(failures), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task ConnectAndPoll(CancellationToken ct, Action onConnected)
    {
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(_binding!.BluetoothAddress).AsTask(ct).WaitAsync(TimeSpan.FromSeconds(15), ct)
            ?? throw new IOException("Sinilink device unavailable");
        var services = await device.GetGattServicesForUuidAsync(ServiceId, BluetoothCacheMode.Uncached).AsTask(ct).WaitAsync(TimeSpan.FromSeconds(15), ct);
        if (services.Status != GattCommunicationStatus.Success || services.Services.Count != 1) throw new IOException($"Sinilink service unavailable: {services.Status}, найдено {services.Services.Count}");
        using var service = services.Services[0];
        var characteristics = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(ct).WaitAsync(TimeSpan.FromSeconds(15), ct);
        if (characteristics.Status != GattCommunicationStatus.Success) throw new IOException($"Sinilink characteristics unavailable: {characteristics.Status}");
        var notify = characteristics.Characteristics.Single(c => c.Uuid == NotifyId);
        var write = characteristics.Characteristics.Single(c => c.Uuid == WriteId);
        var decoder = new SinilinkVolumeDecoder();
        void Received(GattCharacteristic _, GattValueChangedEventArgs e)
        {
            lock (_sync)
            {
                foreach (var value in decoder.Feed(e.CharacteristicValue.ToArray()))
                {
                    _volume = value;
                    if (value > 0) _lastNonzero = value;
                    _lastStatus = Environment.TickCount64;
                }
            }
        }
        notify.ValueChanged += Received;
        try
        {
            service.Session.MaintainConnection = true;
            var subscribed = await notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
            if (subscribed != GattCommunicationStatus.Success) throw new IOException("Sinilink notify unavailable");
            lock (_sync) { _connected = true; _volume = null; _lastStatus = Environment.TickCount64; }
            onConnected();
            _log.LogInformation("Sinilink: связь установлена");
            await Task.Delay(1000, ct);
            long polledAt = long.MinValue / 2;
            while (!ct.IsCancellationRequested)
            {
                int pending;
                lock (_sync) { pending = _pending; _pending = -1; }
                if (pending >= 0)
                {
                    await Write(SinilinkProtocol.SetVolume(pending), ct);
                    polledAt = long.MinValue / 2;
                }
                var now = Environment.TickCount64;
                if (now - polledAt >= 300)
                {
                    await Write(SinilinkProtocol.ReadVolume(), ct);
                    polledAt = now;
                }
                lock (_sync) if (now - _lastStatus >= 3000) throw new IOException("Sinilink status timeout");
                await Task.Delay(70, ct);
            }
        }
        finally
        {
            lock (_sync) { _connected = false; _pending = -1; }
            notify.ValueChanged -= Received;
            try
            {
                await notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (Exception) { /* link already gone */ }
            service.Session.MaintainConnection = false;
        }

        async Task Write(byte[] frame, CancellationToken token)
        {
            var status = await write.WriteValueAsync(frame.AsBuffer(), GattWriteOption.WriteWithResponse).AsTask(token).WaitAsync(TimeSpan.FromSeconds(3), token);
            if (status != GattCommunicationStatus.Success) throw new IOException("Sinilink request failed");
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _task?.Wait(TimeSpan.FromSeconds(2)); } catch (Exception) { }
        _stop.Dispose();
    }
}
