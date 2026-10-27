using System.Reflection;
using System.Runtime.InteropServices;
using DeckPanel.Agent.Actions;
using DeckPanel.Agent.Audio;
using DeckPanel.Agent.Audio.Loopback;
using DeckPanel.Agent.Hardware;
using DeckPanel.Agent.Metrics;
using DeckPanel.Agent.Monitors;
using DeckPanel.Agent.Server;
using DeckPanel.Agent.Tray;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Config;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Monitors;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.State;

namespace DeckPanel.Agent;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    private const int AttachParentProcess = -1;

    /// <summary>
    /// WinExe не имеет консоли. Если вывод уже перенаправлен в файл или канал, ничего не трогаем.
    /// Иначе цепляемся к консоли родителя (запуск из терминала), а при --console открываем свою.
    /// </summary>
    private static void EnsureConsole(bool force)
    {
        if (Console.IsOutputRedirected) return;
        if (!AttachConsole(AttachParentProcess) && force) AllocConsole();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var opts = CliOptions.Parse(args);

        // --elevate: перезапуститься от администратора. Если UAC отклонён, работаем как есть.
        if (opts.Elevate && !Elevation.IsAdministrator() && Elevation.TryRestartElevated(args, waitForThisProcess: false))
            return 0;
        if (opts.WaitPid is { } pid) Elevation.WaitForExit(pid, TimeSpan.FromSeconds(15));

        EnsureConsole(opts.Console);
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* нет консоли */ }

        if (args.Contains("--dump-sensors"))
        {
            using var src = new LhmMetricsSource();
            foreach (var line in src.DumpSensors()) Console.WriteLine(line);
            return 0;
        }

        if (args.Contains("--probe-routing"))
            return Task.Run(() => DeckPanel.Agent.Audio.Loopback.LoopbackProbe.ProbeRouting(args)).GetAwaiter().GetResult();

        if (args.Contains("--session-peak"))
            return Task.Run(() => DeckPanel.Agent.Audio.Loopback.LoopbackProbe.SessionPeak(args)).GetAwaiter().GetResult();

        if (args.Contains("--list-sessions"))
            return Task.Run(() => DeckPanel.Agent.Audio.Loopback.LoopbackProbe.ListSessions(args)).GetAwaiter().GetResult();

        if (args.Contains("--probe-loopback"))
        {
            // Главный поток STA, а звуковая подсистема лучше чувствует себя в MTA
            return Task.Run(() => DeckPanel.Agent.Audio.Loopback.LoopbackProbe.Run(args)).GetAwaiter().GetResult();
        }

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        var store = new ConfigStore(opts.ConfigPath ?? ConfigStore.DefaultPath());
        var config = store.LoadOrCreate();
        if (opts.Port is { } port) config.Port = port;

        // Журнал в файл: агент живёт в фоне без окна, и консольный вывод никто не видит
        var logDir = Path.Combine(Path.GetDirectoryName(store.Path) ?? AppContext.BaseDirectory, "logs");
        var fileLog = new DeckPanel.Agent.Logging.FileLoggerProvider(logDir);
        var logLevel = opts.Verbose ? LogLevel.Debug : Enum.TryParse<LogLevel>(config.LogLevel, true, out var configured) && configured != LogLevel.None ? configured : LogLevel.Information;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            fileLog.Write(LogLevel.Critical, "Crash", "Необработанное исключение, агент завершается", e.ExceptionObject as Exception);
            fileLog.Dispose();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => fileLog.Write(LogLevel.Warning, "Task", "Необработанное исключение в задаче", e.Exception);

        var state = new AgentState(store, config, version);
        var pairing = new PairingService();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
        builder.Logging.AddProvider(fileLog);
        builder.Logging.SetMinimumLevel(logLevel);
        if (logLevel > LogLevel.Debug)
        {
            // Без --verbose не шумим журналом каждого HTTP-запроса.
            builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning);
        }
        builder.WebHost.ConfigureKestrel(k => k.ListenAnyIP(config.Port));

        builder.Services.AddSingleton(state);
        builder.Services.AddSingleton(pairing);
        builder.Services.AddSingleton<DeckPanel.Core.Network.IInternetProbe,DeckPanel.Agent.Network.GoogleInternetProbe>();
        builder.Services.AddSingleton(sp=>new DeckPanel.Core.Network.InternetMonitor(config,state.SyncRoot,sp.GetRequiredService<DeckPanel.Core.Network.IInternetProbe>()));
        builder.Services.AddSingleton(_ => new MetricsService(new LhmMetricsSource()));
        builder.Services.AddSingleton(sp => new SinilinkClient(
            Path.Combine(Path.GetDirectoryName(store.Path) ?? AppContext.BaseDirectory, "sinilink.json"),
            sp.GetRequiredService<ILogger<SinilinkClient>>()));
        builder.Services.AddSingleton(sp => new MixerService(
            config.Mixer, state.SyncRoot, state.Persist, () => new NAudioBackend(sp.GetRequiredService<SinilinkClient>()),
            audienceFactory: () => new AudienceEngine(sp.GetRequiredService<ILoggerFactory>().CreateLogger("DeckPanel.Audience"), sp.GetRequiredService<DeckPanel.Core.Mic.MicTap>())));
        builder.Services.AddSingleton(_ => new MonitorsService(
            config.Monitors, state.SyncRoot, state.Persist, () => new WindowsMonitorBackend(),
            screenBackendFactory: () => new WindowsScreenBackend()));
        builder.Services.AddSingleton(sp => new DeckPanel.Core.Tools.ToolsService(
            config.Tools, state.SyncRoot, state.Persist,
            () => new DeckPanel.Agent.Tools.WindowsScriptRunner(),
            () => new DeckPanel.Agent.Tools.WindowsMouseClicker(),
            () => new DeckPanel.Agent.Tools.WindowsHotkeyBackend()));
        builder.Services.AddSingleton<DeckPanel.Core.Mic.MicTap>();
        builder.Services.AddSingleton(sp => new DeckPanel.Core.Mic.MicService(
            config, state.SyncRoot, state.Persist,
            () => new DeckPanel.Agent.Mic.MicEngine(sp.GetRequiredService<ILoggerFactory>().CreateLogger("DeckPanel.Mic"), sp.GetRequiredService<DeckPanel.Core.Mic.MicTap>()),
            DeckPanel.Agent.Mic.MicEngine.ListInputs,
            sp.GetRequiredService<DeckPanel.Core.Mic.MicTap>()));
        builder.Services.AddSingleton<DeckPanel.Core.Weather.IWeatherSource>(_ => new DeckPanel.Agent.Weather.ConfiguredWeatherSource(state));
        builder.Services.AddSingleton(sp => new DeckPanel.Core.Weather.WeatherService(config, state.SyncRoot, sp.GetRequiredService<DeckPanel.Core.Weather.IWeatherSource>()));
        builder.Services.AddSingleton<DeckPanel.Core.Updates.IUpdateSource, DeckPanel.Agent.Updates.GitHubUpdateSource>();
        builder.Services.AddSingleton<DeckPanel.Core.Updates.IUpdateInstaller, DeckPanel.Agent.Updates.WindowsUpdateInstaller>();
        builder.Services.AddSingleton(sp => new DeckPanel.Core.Updates.UpdateService(config, state.SyncRoot, version,
            sp.GetRequiredService<DeckPanel.Core.Updates.IUpdateSource>(), sp.GetRequiredService<DeckPanel.Core.Updates.IUpdateInstaller>(),
            async () => { await Task.Delay(1500); Environment.Exit(0); }));
        builder.Services.AddSingleton<ActionsService>();
        builder.Services.AddSingleton<BuiltinActionHandler>();
        builder.Services.AddSingleton<WindowsMediaActionHandler>();
        builder.Services.AddSingleton<ObsActionHandler>();
        builder.Services.AddSingleton<DiscordActionHandler>();
        builder.Services.AddSingleton<MetricsActionHandler>();
        builder.Services.AddSingleton<SerialHardwareBridge>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SerialHardwareBridge>());
        builder.Services.AddSingleton<DeckPanel.Core.Alerts.AlertService>();
        builder.Services.AddSingleton(sp => new DeckPanel.Core.Schedule.ScheduleService(state.Config.Schedule, () => state.Persist()));
        builder.Services.AddSingleton(sp => new DeckPanel.Core.Voice.VoiceExecutor(state, sp.GetRequiredService<MixerService>(), sp.GetRequiredService<ActionsService>(),
            sp.GetRequiredService<MetricsService>(), sp.GetRequiredService<DeckPanel.Core.Weather.WeatherService>(), sp.GetRequiredService<DeckPanel.Core.Alerts.AlertService>(),
            sp.GetRequiredService<DeckPanel.Core.Schedule.ScheduleService>(), null, sp.GetRequiredService<DeckPanel.Core.Monitors.MonitorsService>()));
        builder.Services.AddHostedService<DeckPanel.Agent.Server.ScheduleHost>();
        builder.Services.AddSingleton<DeckPanel.Core.Assistant.AssistantLog>();
        builder.Services.AddSingleton<WsHub>();
        builder.Services.AddHostedService<DiscoveryResponder>();
        builder.Services.AddHostedService<ScreensaverFeed>();

        var app = builder.Build();
        app.Services.GetRequiredService<DeckPanel.Core.Network.InternetMonitor>().Start();
        var mixer = app.Services.GetRequiredService<MixerService>();
        var hwBridge = app.Services.GetRequiredService<SerialHardwareBridge>();
        mixer.VuSampled += s => hwBridge.SendVuLevels(s.Levels);
        // Кто включил или выключил «Mute all»: если звук пропал сам по себе, источник виден в журнале
        mixer.MuteAllChanged += (muted, source) => app.Logger.LogInformation("Mute all: {State} (источник: {Source})", muted ? "включён" : "выключен", source);
        app.Services.GetRequiredService<SinilinkClient>().Start();
        mixer.Start();
        var widget = new DeckPanel.Agent.Widget.MiniMixerHost(mixer, config.Widget, state.Persist);
        app.Services.GetRequiredService<MonitorsService>().Start();

        var actions = app.Services.GetRequiredService<ActionsService>();
        actions.RegisterHandler(app.Services.GetRequiredService<BuiltinActionHandler>());
        actions.RegisterHandler(app.Services.GetRequiredService<WindowsMediaActionHandler>());
        actions.RegisterHandler(app.Services.GetRequiredService<ObsActionHandler>());
        actions.RegisterHandler(app.Services.GetRequiredService<DiscordActionHandler>());
        actions.RegisterHandler(app.Services.GetRequiredService<MetricsActionHandler>());
        actions.RegisterHandler(new ScreenActionHandler(app.Services.GetRequiredService<MonitorsService>()));
        var tools = app.Services.GetRequiredService<DeckPanel.Core.Tools.ToolsService>();
        actions.RegisterHandler(new ToolsActionHandler(tools));
        var micFx = app.Services.GetRequiredService<DeckPanel.Core.Mic.MicService>();
        actions.RegisterHandler(new MicActionHandler(micFx));
        micFx.Start();
        app.Services.GetRequiredService<DeckPanel.Core.Weather.WeatherService>().Start();
        app.Services.GetRequiredService<DeckPanel.Core.Updates.UpdateService>().Start();
        actions.RegisterHandler(new DeckPanel.Agent.Widget.WidgetActionHandler(widget));
        // Горячие клавиши запускают те же действия, что и кнопки пульта
        tools.ExecuteAction = (type, parameters) => actions.ExecuteActionAsync(type, parameters);
        tools.Start();

        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.MapAgentEndpoints();

        var loggers = app.Services.GetRequiredService<ILoggerFactory>();
        var log = loggers.CreateLogger("DeckPanel");
        log.LogInformation("Запуск агента {Version}, .NET {Runtime}, {Os}, администратор: {Admin}, порт {Port}, журнал: {LogDir}, уровень {Level}",
            version, Environment.Version, Environment.OSVersion.VersionString, Elevation.IsAdministrator(), config.Port, logDir, logLevel);
        log.LogInformation("Аргументы: {Args}", string.Join(' ', args));

        // Сообщения служб о неудачах (скрипты, горячие клавиши, мониторы, Audience) пишем в журнал: в панели они видны недолго
        void LogNotices()
        {
            var toolsLog = loggers.CreateLogger("Tools");
            string? lastTools = null;
            app.Services.GetRequiredService<DeckPanel.Core.Tools.ToolsService>().StateChanged += s =>
            {
                if (s.Notice is not null && s.Notice != lastTools) toolsLog.LogWarning("{Notice}", s.Notice);
                lastTools = s.Notice;
            };
            var monitorsLog = loggers.CreateLogger("Monitors");
            long lastMonitors = 0;
            app.Services.GetRequiredService<MonitorsService>().StateChanged += s =>
            {
                if (s.Notice is { } n && n.At != lastMonitors)
                {
                    lastMonitors = n.At;
                    if (n.Ok) monitorsLog.LogInformation("{Notice}", n.Message); else monitorsLog.LogWarning("{Notice}", n.Message);
                }
            };
            var audienceLog = loggers.CreateLogger("Audience.Status");
            string? lastAudience = null;
            mixer.StateChanged += s =>
            {
                var message = s.Audience?.Message;
                if (message is not null && message != lastAudience) audienceLog.LogInformation("{Message}", message);
                lastAudience = message;
            };
        }
        LogNotices();
        var pin = pairing.IssuePin();
        // PIN в файл журнала не пишем: файлы журнала можно пересылать. В консоль (--console) он выводится, в панели есть кнопка 📱
        log.LogInformation("DeckPanel Agent {Version}. Панель: http://localhost:{Port}/", version, config.Port);
        try { Console.WriteLine($"PIN для подключения: {pin}"); } catch (Exception) { /* нет консоли */ }
        log.LogInformation("Конфиг: {Path}", store.Path);

        var hostTask = app.RunAsync();

        // Для тестов и CI: завершить процесс сам, чтобы не оставлять фоновых агентов.
        if (opts.ExitAfterSeconds is { } secs)
            _ = Task.Delay(TimeSpan.FromSeconds(secs)).ContinueWith(async _ => { await app.StopAsync(); Environment.Exit(0); });

        if (opts.NoTray)
        {
            hostTask.GetAwaiter().GetResult();
            return 0;
        }

        // Трей живёт в главном STA-потоке, веб-сервер — в фоне.
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var tray = new TrayApp(state, pairing, log, () => app.StopAsync(), args, app.Services.GetRequiredService<MonitorsService>().ReleaseScreenTools, widget.Toggle);
        Application.Run(tray);
        hostTask.GetAwaiter().GetResult();
        return 0;
    }
}

internal sealed record CliOptions(bool Console, bool NoTray, bool Verbose, bool Elevate, int? Port, string? ConfigPath, int? WaitPid, int? ExitAfterSeconds)
{
    public static CliOptions Parse(string[] args)
    {
        bool console = false, noTray = false, verbose = false, elevate = false;
        int? port = null, waitPid = null, exitAfter = null;
        string? configPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--console": console = true; break;
                case "--no-tray": noTray = true; console = true; break;
                case "--verbose" or "-v": verbose = true; break;
                case "--elevate": elevate = true; break;
                case "--exit-after" when i + 1 < args.Length && int.TryParse(args[i + 1], out var ea): exitAfter = ea; i++; break;
                case "--wait-pid" when i + 1 < args.Length && int.TryParse(args[i + 1], out var wp): waitPid = wp; i++; break;
                case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out var p): port = p; i++; break;
                case "--config" when i + 1 < args.Length: configPath = args[++i]; break;
            }
        }
        return new CliOptions(console, noTray, verbose, elevate, port, configPath, waitPid, exitAfter);
    }
}
