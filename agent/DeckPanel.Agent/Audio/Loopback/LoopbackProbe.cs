using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DeckPanel.Agent.Audio.Loopback;

/// <summary>
/// Проверка захвата звука процесса: DeckPanel.Agent.exe --probe-loopback [часть имени устройства].
/// Агент сам играет тон в указанное устройство (по умолчанию виртуальный кабель, наушники при этом молчат),
/// захватывает собственный процесс и показывает уровень при разной громкости и mute своей сессии.
/// Отвечает на два вопроса: работает ли захват на этой Windows и зависит ли захваченный звук от громкости приложения.
/// </summary>
internal static class LoopbackProbe
{
    /// <summary>DeckPanel.Agent.exe --probe-routing pid [часть имени устройства|reset]: назначить приложению устройство вывода и прочитать назначение обратно.</summary>
    public static int ProbeRouting(string[] args)
    {
        var rest = args.SkipWhile(a => a != "--probe-routing").Skip(1).ToList();
        Console.WriteLine($"Маршрутизация приложений доступна: {DeckPanel.Agent.Audio.WindowsAppAudioRouting.IsAvailable}");
        if (rest.Count == 0 || !int.TryParse(rest[0], out var pid)) return 0;
        Console.WriteLine($"Сейчас у pid {pid}: {DeckPanel.Agent.Audio.WindowsAppAudioRouting.Get(pid) ?? "по умолчанию"}");
        if (rest.Count < 2) return 0;

        string? endpoint = null;
        if (rest[1] != "reset")
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                .FirstOrDefault(d => d.FriendlyName.Contains(rest[1], StringComparison.OrdinalIgnoreCase));
            if (device is null) { Console.WriteLine("Устройство не найдено"); return 2; }
            endpoint = device.ID;
            Console.WriteLine($"Назначаем «{device.FriendlyName}»");
        }
        Console.WriteLine($"Set -> {DeckPanel.Agent.Audio.WindowsAppAudioRouting.Set(pid, endpoint)}");
        Console.WriteLine($"Теперь у pid {pid}: {DeckPanel.Agent.Audio.WindowsAppAudioRouting.Get(pid) ?? "по умолчанию"}");
        return 0;
    }

    /// <summary>
    /// DeckPanel.Agent.exe --session-peak [часть имени устройства] [секунды]: максимальный пик сессий на устройстве вывода (кроме этого процесса).
    /// Печатает «PEAK 0.0263» (линейная амплитуда). Точнее записи с кабеля через dshow: это пик, который Windows видит на входе устройства.
    /// </summary>
    public static int SessionPeak(string[] args)
    {
        var rest = args.SkipWhile(a => a != "--session-peak").Skip(1).Where(a => !a.StartsWith("--")).ToList();
        var filter = rest.Count > 0 ? rest[0] : "VB-Audio Virtual Cable";
        var seconds = rest.Count > 1 && double.TryParse(rest[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec) ? sec : 2;
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains(filter, StringComparison.OrdinalIgnoreCase) && !d.FriendlyName.Contains("16 Ch"));
        if (device is null) { Console.WriteLine("NO_DEVICE"); return 2; }

        float max = 0;
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            device.AudioSessionManager.RefreshSessions();
            var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                if (sessions[i].IsSystemSoundsSession || sessions[i].GetProcessID == (uint)Environment.ProcessId) continue;
                max = Math.Max(max, sessions[i].AudioMeterInformation.MasterPeakValue);
            }
            Thread.Sleep(15);
        }
        Console.WriteLine("PEAK " + max.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture));
        return 0;
    }

    /// <summary>DeckPanel.Agent.exe --list-sessions [часть имени устройства]: кто сейчас играет на устройство вывода и с каким пиком.</summary>
    public static int ListSessions(string[] args)
    {
        var filter = args.SkipWhile(a => a != "--list-sessions").Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? "VB-Audio Virtual Cable";
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                     .Where(d => d.FriendlyName.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"Устройство: {device.FriendlyName}  (пик устройства {device.AudioMeterInformation.MasterPeakValue:0.0000})");
            device.AudioSessionManager.RefreshSessions();
            var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                string name;
                try { name = s.IsSystemSoundsSession ? "системные звуки" : System.Diagnostics.Process.GetProcessById((int)s.GetProcessID).ProcessName; }
                catch { name = $"pid {s.GetProcessID}"; }
                Console.WriteLine($"  сессия: {name} (pid {s.GetProcessID}), состояние {s.State}, пик {s.AudioMeterInformation.MasterPeakValue:0.0000}, громкость {s.SimpleAudioVolume.Volume:0.00}");
            }
            if (sessions.Count == 0) Console.WriteLine("  сессий нет");
        }
        return 0;
    }

    public static int Run(string[] args)
    {
        var filter = args.SkipWhile(a => a != "--probe-loopback").Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? "VB-Audio Virtual Cable";
        Console.WriteLine($"Windows {Environment.OSVersion.Version}, процесс {Environment.ProcessId}");

        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains(filter, StringComparison.OrdinalIgnoreCase) && !d.FriendlyName.Contains("16 Ch"));
        if (device is null)
        {
            Console.WriteLine($"Устройство вывода «{filter}» не найдено. Доступные:");
            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) Console.WriteLine("  " + d.FriendlyName);
            return 2;
        }
        Console.WriteLine($"Играем тон на: {device.FriendlyName}");

        var tone = new SignalGenerator(48000, 2) { Frequency = 440, Gain = 0.5, Type = SignalGeneratorType.Sin };
        using var output = new WasapiOut(device, AudioClientShareMode.Shared, false, 100);
        output.Init(tone.ToWaveProvider());
        output.Play();

        AudioSessionControl? mine = null;
        for (var i = 0; i < 40 && mine is null; i++)
        {
            Thread.Sleep(100);
            device.AudioSessionManager.RefreshSessions();
            var sessions = device.AudioSessionManager.Sessions;
            for (var k = 0; k < sessions.Count; k++)
                if (sessions[k].GetProcessID == (uint)Environment.ProcessId) mine = sessions[k];
        }
        if (mine is null)
        {
            Console.WriteLine("Собственная аудиосессия не появилась.");
            return 3;
        }

        ProcessLoopbackCapture capture;
        try
        {
            capture = ProcessLoopbackCapture.Start(Environment.ProcessId);
        }
        catch (Exception ex)
        {
            Console.WriteLine("ЗАХВАТ НЕ РАБОТАЕТ: " + ex.Message);
            return 4;
        }

        using (capture)
        {
            var volume = mine.SimpleAudioVolume;
            Measure(capture, "громкость сессии 100%", () => { volume.Mute = false; volume.Volume = 1.0f; });
            Measure(capture, "громкость сессии 50% ", () => volume.Volume = 0.5f);
            Measure(capture, "громкость сессии 20% ", () => volume.Volume = 0.2f);
            Measure(capture, "громкость сессии 1%  ", () => volume.Volume = 0.01f);
            Measure(capture, "громкость сессии 0.1%", () => volume.Volume = 0.001f);
            Measure(capture, "mute сессии          ", () => { volume.Volume = 1.0f; volume.Mute = true; });
            Measure(capture, "mute снят, 100%      ", () => volume.Mute = false);

            // Резкие прыжки громкости: через сколько захват отражает новое значение
            foreach (var (from, to) in new[] { (1.0f, 0.001f), (0.001f, 1.0f), (0.4f, 0.001f), (0.001f, 0.4f) })
            {
                volume.Volume = from;
                Thread.Sleep(1500);
                var scratch = new float[48000 * 2];
                capture.Read(scratch, 0, scratch.Length);
                var expectedFrom = 0.5f * from * from;
                var expectedTo = 0.5f * to * to;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                volume.Volume = to;
                double? firstChange = null, settled = null;
                for (var k = 0; k < 150 && settled is null; k++)
                {
                    Thread.Sleep(20);
                    var got = capture.Read(scratch, 0, scratch.Length);
                    if (got == 0) continue;
                    float peak = 0;
                    for (var i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(scratch[i]));
                    var t = sw.Elapsed.TotalMilliseconds;
                    // доля пути от старого уровня к новому в логарифмической шкале
                    var frac = (Math.Log(peak + 1e-12) - Math.Log(expectedFrom)) / (Math.Log(expectedTo) - Math.Log(expectedFrom));
                    if (firstChange is null && frac > 0.05) firstChange = t;
                    if (frac > 0.95) settled = t;
                }
                Console.WriteLine($"прыжок {from * 100:0.#}% -> {to * 100:0.#}%: начало изменения {firstChange:0} мс, установилось {settled:0} мс");
            }
        }
        output.Stop();
        Console.WriteLine("Готово.");
        return 0;
    }

    private static void Measure(ProcessLoopbackCapture capture, string label, Action change)
    {
        change();
        Thread.Sleep(500); // даём изменению дойти до звукового движка
        var scratch = new float[48000 * 2];
        capture.Read(scratch, 0, scratch.Length); // сбрасываем накопленное

        double sumSquares = 0;
        long n = 0;
        float peak = 0;
        var until = DateTime.UtcNow.AddMilliseconds(1500);
        while (DateTime.UtcNow < until)
        {
            Thread.Sleep(40);
            var got = capture.Read(scratch, 0, scratch.Length);
            for (var i = 0; i < got; i++)
            {
                var a = Math.Abs(scratch[i]);
                if (a > peak) peak = a;
                sumSquares += scratch[i] * scratch[i];
            }
            n += got;
        }
        var rms = n > 0 ? Math.Sqrt(sumSquares / n) : 0;
        Console.WriteLine($"{label}: пик {peak:E3}, rms {rms:E3}, сэмплов {n}");
    }
}
