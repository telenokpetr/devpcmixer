using System.Runtime.InteropServices;
using DeckPanel.Core.Audio;

namespace DeckPanel.Agent.Audio.Loopback;

/// <summary>
/// Захват звука одного процесса (и его дочерних процессов) через process loopback. Приложение при этом продолжает
/// играть на устройство по умолчанию как обычно. Захваченный звук складывается в кольцевой буфер float, 48 кГц, стерео.
/// </summary>
public sealed class ProcessLoopbackCapture : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new(false);
    private volatile bool _stop;
    private Exception? _startError;
    private readonly FloatRing _ring;

    public int ProcessId { get; }

    /// <summary>Пик последнего считанного блока, 0..1. Для проверок и индикаторов.</summary>
    public float LastPeak => _lastPeak;
    private volatile float _lastPeak;

    /// <summary>Сколько сэмплов (по всем каналам) ждёт в буфере.</summary>
    public int Buffered => _ring.Count;

    private ProcessLoopbackCapture(int processId, FloatRing ring)
    {
        ProcessId = processId;
        _ring = ring;
        _thread = new Thread(Run) { IsBackground = true, Name = $"DeckPanel.Loopback.{processId}" };
    }

    /// <summary>Запускает захват. Бросает исключение, если Windows не смогла активировать захват процесса.</summary>
    /// <param name="target">Буфер, в который пишет захват. Без него создаётся собственный на полсекунды, его читают через Read.</param>
    public static ProcessLoopbackCapture Start(int processId, FloatRing? target = null, TimeSpan? timeout = null)
    {
        var capture = new ProcessLoopbackCapture(processId, target ?? new FloatRing(SampleRate * Channels / 2));
        capture._thread.Start();
        if (!capture._started.Wait(timeout ?? TimeSpan.FromSeconds(5)))
        {
            capture.Dispose();
            throw new TimeoutException("Захват процесса не запустился вовремя");
        }
        if (capture._startError is not null)
        {
            var error = capture._startError;
            capture.Dispose();
            throw new InvalidOperationException($"Не удалось захватить звук процесса {processId}: {error.Message}", error);
        }
        return capture;
    }

    /// <summary>Забирает накопленные сэмплы (чередующиеся L R). Возвращает, сколько записано в буфер.</summary>
    public int Read(float[] destination, int offset, int count) => _ring.Read(destination, offset, count);

    private void Run()
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        var signal = new AutoResetEvent(false);
        try
        {
            client = Activate(ProcessId);

            var format = WaveFormatEx.Float32(SampleRate, Channels);
            var flags = LoopbackNative.StreamFlagsLoopback | LoopbackNative.StreamFlagsEventCallback
                      | LoopbackNative.StreamFlagsAutoConvertPcm | LoopbackNative.StreamFlagsSrcDefaultQuality;
            Check(client.Initialize(0, flags, 1_000_000, 0, ref format, IntPtr.Zero), "Initialize");
            Check(client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle()), "SetEventHandle");

            var iid = LoopbackNative.IidCaptureClient;
            Check(client.GetService(ref iid, out var service), "GetService");
            capture = (IAudioCaptureClient)service;
            Check(client.Start(), "Start");
        }
        catch (Exception ex)
        {
            _startError = ex;
            _started.Set();
            Release(client, capture);
            signal.Dispose();
            return;
        }

        _started.Set();
        var scratch = new float[SampleRate * Channels / 5];
        try
        {
            while (!_stop)
            {
                if (!signal.WaitOne(100)) continue;
                while (!_stop && capture.GetNextPacketSize(out var frames) == 0 && frames > 0)
                {
                    if (capture.GetBuffer(out var data, out var got, out var bufferFlags, out _, out _) != 0) break;
                    try
                    {
                        var samples = (int)got * Channels;
                        if (samples > scratch.Length) scratch = new float[samples];
                        if ((bufferFlags & LoopbackNative.BufferFlagsSilent) != 0)
                        {
                            Array.Clear(scratch, 0, samples);
                        }
                        else
                        {
                            Marshal.Copy(data, scratch, 0, samples);
                        }

                        float peak = 0;
                        for (var i = 0; i < samples; i++)
                        {
                            var a = Math.Abs(scratch[i]);
                            if (a > peak) peak = a;
                        }
                        _lastPeak = peak;
                        _ring.Write(scratch, 0, samples);
                    }
                    finally
                    {
                        capture.ReleaseBuffer(got);
                    }
                }
            }
        }
        catch (Exception)
        {
            // процесс закрылся или устройство исчезло: захват просто заканчивается
        }
        finally
        {
            try { client.Stop(); } catch { }
            Release(client, capture);
            signal.Dispose();
        }
    }

    private static IAudioClient Activate(int processId)
    {
        // PROPVARIANT типа VT_BLOB, внутри параметры активации: тип 1 (process loopback), id процесса, режим 0 (включая дочерние)
        const ushort vtBlob = 65;
        var blob = Marshal.AllocHGlobal(12);
        var variant = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(blob, 0, 1);
            Marshal.WriteInt32(blob, 4, processId);
            Marshal.WriteInt32(blob, 8, 0);

            for (var i = 0; i < 24; i += 8) Marshal.WriteInt64(variant, i, 0);
            Marshal.WriteInt16(variant, 0, unchecked((short)vtBlob));
            Marshal.WriteInt32(variant, 8, 12);
            Marshal.WriteIntPtr(variant, 16, blob);

            var handler = new ActivationHandler();
            LoopbackNative.ActivateAudioInterfaceAsync(LoopbackNative.ProcessLoopbackDevice, LoopbackNative.IidAudioClient, variant, handler, out _);
            if (!handler.Result.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("Windows не ответила на активацию захвата");
            return handler.Result.Result;
        }
        finally
        {
            Marshal.FreeHGlobal(variant);
            Marshal.FreeHGlobal(blob);
        }
    }

    private static void Check(int hr, string step)
    {
        if (hr < 0) throw new InvalidOperationException($"{step}: 0x{hr:X8}", Marshal.GetExceptionForHR(hr));
    }

    private static void Release(IAudioClient? client, IAudioCaptureClient? capture)
    {
        try { if (capture is not null) Marshal.ReleaseComObject(capture); } catch { }
        try { if (client is not null) Marshal.ReleaseComObject(client); } catch { }
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(2));
        _started.Dispose();
    }
}
