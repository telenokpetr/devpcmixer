using DeckPanel.Core.Hardware;

namespace DeckPanel.Tests;

public class SerialProbeTests
{
    private sealed class FakePort : IProbePort
    {
        public string Name = "";
        public bool Opened;
        public bool Disposed;
        public readonly List<string> Written = new();
        public Func<string?> Read = () => throw new TimeoutException();
        public Exception? OpenError;
        public Exception? WriteError;

        public void Open()
        {
            if (OpenError is not null) throw OpenError;
            Opened = true;
        }

        public void WriteLine(string text)
        {
            if (WriteError is not null) throw WriteError;
            Written.Add(text);
        }

        public string? ReadLine() => Read();
        public void Dispose() => Disposed = true;
    }

    private static (Func<string, IProbePort> Create, Dictionary<string, FakePort> Ports) Factory(params (string Name, Action<FakePort> Setup)[] ports)
    {
        var map = new Dictionary<string, FakePort>();
        foreach (var (name, setup) in ports)
        {
            var p = new FakePort { Name = name };
            setup(p);
            map[name] = p;
        }
        return (n => map[n], map);
    }

    [Fact]
    public void Silent_port_is_closed_and_not_adopted()
    {
        // главная ошибка прежней версии: ReadLine бросал TimeoutException, и порт оставался открытым
        var (create, ports) = Factory(("COM3", _ => { }));

        var found = SerialProbe.FindController(new[] { "COM3" }, create);

        Assert.Null(found);
        Assert.True(ports["COM3"].Opened);
        Assert.True(ports["COM3"].Disposed);
    }

    [Fact]
    public void Single_silent_port_is_not_adopted_just_because_it_is_the_only_one()
    {
        var (create, ports) = Factory(("COM7", _ => { }));

        Assert.Null(SerialProbe.FindController(new[] { "COM7" }, create));
        Assert.True(ports["COM7"].Disposed);
    }

    [Fact]
    public void Responding_controller_is_returned_open_and_others_are_closed()
    {
        var (create, ports) = Factory(
            ("COM3", _ => { }),                                   // молчит
            ("COM4", p => p.Read = () => "garbage"),              // отвечает чужим
            ("COM5", p => p.Read = () => "PONG"),                 // наш контроллер
            ("COM6", p => p.Read = () => "PONG"));                // до него не дойдём

        var found = SerialProbe.FindController(new[] { "COM3", "COM4", "COM5", "COM6" }, create);

        Assert.Same(ports["COM5"], found);
        Assert.False(ports["COM5"].Disposed);
        Assert.Equal(new[] { "PING" }, ports["COM5"].Written);
        Assert.True(ports["COM3"].Disposed);
        Assert.True(ports["COM4"].Disposed);
        Assert.False(ports["COM6"].Opened); // после успеха остальные порты не трогаем
    }

    [Fact]
    public void Open_and_write_errors_dispose_the_port_and_report_the_failure()
    {
        var failures = new List<(string, string)>();
        var (create, ports) = Factory(
            ("COM3", p => p.OpenError = new UnauthorizedAccessException("занят")),
            ("COM4", p => p.WriteError = new IOException("обрыв")),
            ("COM5", p => p.Read = () => "WELCOME"));

        var found = SerialProbe.FindController(new[] { "COM3", "COM4", "COM5" }, create, (n, ex) => failures.Add((n, ex.GetType().Name)));

        Assert.Same(ports["COM5"], found);
        Assert.True(ports["COM3"].Disposed);
        Assert.True(ports["COM4"].Disposed);
        Assert.Contains(("COM3", nameof(UnauthorizedAccessException)), failures);
        Assert.Contains(("COM4", nameof(IOException)), failures);
    }

    [Fact]
    public void Factory_failure_does_not_stop_the_search()
    {
        var (create, ports) = Factory(("COM5", p => p.Read = () => "PONG"));
        IProbePort Create(string name) => name == "COM3" ? throw new InvalidOperationException("нет драйвера") : create(name);

        var found = SerialProbe.FindController(new[] { "COM3", "COM5" }, Create);

        Assert.Same(ports["COM5"], found);
    }

    [Fact]
    public void Dispose_failure_is_swallowed()
    {
        var port = new ThrowingDisposePort();

        var ex = Record.Exception(() => SerialProbe.FindController(new[] { "COM3" }, _ => port));

        Assert.Null(ex);
        Assert.True(port.DisposeCalled);
    }

    private sealed class ThrowingDisposePort : IProbePort
    {
        public bool DisposeCalled;
        public void Open() { }
        public void WriteLine(string text) { }
        public string? ReadLine() => "nope";
        public void Dispose() { DisposeCalled = true; throw new ObjectDisposedException("port"); }
    }

    [Fact]
    public void Cancellation_stops_before_touching_more_ports()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (create, ports) = Factory(("COM3", p => p.Read = () => "PONG"));

        var found = SerialProbe.FindController(new[] { "COM3" }, create, ct: cts.Token);

        Assert.Null(found);
        Assert.False(ports["COM3"].Opened);
    }

    [Fact]
    public void No_ports_means_no_controller() =>
        Assert.Null(SerialProbe.FindController(Array.Empty<string>(), _ => throw new InvalidOperationException()));

    [Theory]
    [InlineData("PONG", true)]
    [InlineData("  PONG\r\n", true)]
    [InlineData("WELCOME", true)]
    [InlineData("DECKPANEL 0.1.0", true)]
    [InlineData("deckpanel v2", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("OK", false)]
    [InlineData("+CME ERROR", false)]
    [InlineData("ping", false)]   // эхо нашего же PING не считается ответом контроллера
    public void Handshake_replies(string? reply, bool expected) =>
        Assert.Equal(expected, SerialProbe.IsHandshakeReply(reply));

    private static readonly Dictionary<string, string> Present = new()
    {
        [@"\Device\Serial0"] = "COM1",       // встроенный
        [@"\Device\BthModem0"] = "COM4",     // Bluetooth
        [@"\Device\BthModem1"] = "COM5",
        [@"\Device\Silabser0"] = "COM12",    // CP210x, типичная плата ESP32
        [@"\Device\USBSER000"] = "COM7",     // USB CDC, например ESP32-S3
        [@"\Device\VCP0"] = "COM9",          // FTDI
    };

    [Fact]
    public void Only_present_usb_ports_are_selected_and_sorted_by_number()
    {
        var result = SerialProbe.SelectUsbCandidates(Present, new[] { "COM7", "COM9", "COM12" });

        Assert.Equal(new[] { "COM7", "COM9", "COM12" }, result);
    }

    [Fact]
    public void Bluetooth_and_builtin_ports_are_excluded_even_if_a_stale_usb_device_used_the_same_number()
    {
        // в реестре остался давно отключённый USB-адаптер на COM4, а сейчас этот номер занял Bluetooth
        var result = SerialProbe.SelectUsbCandidates(Present, new[] { "COM4", "COM5", "COM1" });

        Assert.Empty(result);
    }

    [Fact]
    public void Disconnected_usb_devices_are_not_probed()
    {
        // COM3 есть в списке USB-устройств, но порта сейчас нет в системе
        var result = SerialProbe.SelectUsbCandidates(Present, new[] { "COM3", "COM7" });

        Assert.Equal(new[] { "COM7" }, result);
    }

    [Fact]
    public void Port_names_are_compared_case_insensitively_and_returned_in_upper_case()
    {
        var present = new Dictionary<string, string> { [@"\Device\USBSER000"] = "com7" };

        Assert.Equal(new[] { "COM7" }, SerialProbe.SelectUsbCandidates(present, new[] { "COM7" }));
    }

    [Fact]
    public void Empty_inputs_give_no_candidates()
    {
        Assert.Empty(SerialProbe.SelectUsbCandidates(new Dictionary<string, string>(), new[] { "COM7" }));
        Assert.Empty(SerialProbe.SelectUsbCandidates(Present, Array.Empty<string>()));
        Assert.Empty(SerialProbe.SelectUsbCandidates(
            new Dictionary<string, string> { [@"\Device\USBSER000"] = "" }, new[] { "", "COM7" }));
    }
}
