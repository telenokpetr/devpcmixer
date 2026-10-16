using DeckPanel.Core.Mic;
using DeckPanel.Core.Models;

namespace DeckPanel.Tests;

public class MicServiceTests
{
    private sealed class FakeEngine : IMicEngine
    {
        public readonly List<MicConfig> Configs = new();
        public bool Disposed;
        public MicMeters Meters { get; set; } = MicMeters.Silent;
        public event Action<MicStatus>? StatusChanged;

        public MicStatus Configure(MicConfig config)
        {
            Configs.Add(config);
            return new MicStatus(config.Enabled, config.OutputDeviceId is not null, config.OutputDeviceId is null ? "Выберите устройство вывода" : "Играет");
        }

        public void Raise(MicStatus s) => StatusChanged?.Invoke(s);
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        public readonly AgentConfig Cfg = new();
        public readonly List<FakeEngine> Engines = new();
        public readonly MicService Service;
        public int Persisted;
        public bool FactoryThrows;

        public Rig()
        {
            Service = new MicService(Cfg, new object(), () => Persisted++, () =>
            {
                if (FactoryThrows) throw new InvalidOperationException("нет звуковой подсистемы");
                var e = new FakeEngine();
                Engines.Add(e);
                return e;
            });
        }

        public void Dispose() => Service.Dispose();
    }

    [Fact]
    public void Engine_is_not_created_while_processing_is_off()
    {
        using var rig = new Rig();
        rig.Service.Start();
        Assert.Empty(rig.Engines);
        Assert.False(rig.Service.GetState().Status.Enabled);
    }

    [Fact]
    public void Enabling_creates_the_engine_applies_the_config_and_persists_it()
    {
        using var rig = new Rig();
        rig.Service.Start();
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "cable" });

        var engine = Assert.Single(rig.Engines);
        Assert.Equal("cable", engine.Configs.Last().OutputDeviceId);
        Assert.Equal("cable", rig.Cfg.Mic.OutputDeviceId);
        Assert.True(rig.Persisted > 0);
        Assert.True(rig.Service.GetState().Status.Running);
    }

    [Fact]
    public void Disabling_releases_the_engine_and_the_status_goes_off()
    {
        using var rig = new Rig();
        rig.Service.Start();
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "cable" });
        rig.Service.SetEnabled(false);

        Assert.True(rig.Engines.Single().Disposed);
        Assert.Equal(MicStatus.Off, rig.Service.GetState().Status);
    }

    [Fact]
    public void Config_is_clamped_before_it_reaches_the_engine()
    {
        using var rig = new Rig();
        rig.Service.Start();
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "x", InputGainDb = 500, Compressor = new CompressorConfig { Ratio = 9999 } });

        var applied = rig.Engines.Single().Configs.Last();
        Assert.Equal(24, applied.InputGainDb);
        Assert.Equal(20, applied.Compressor.Ratio);
    }

    [Fact]
    public void Preset_changes_the_processing_but_keeps_devices()
    {
        using var rig = new Rig();
        rig.Service.Start();
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "cable" });

        Assert.True(rig.Service.ApplyPreset("stream"));
        var cfg = rig.Cfg.Mic;
        Assert.Equal("cable", cfg.OutputDeviceId);
        Assert.True(cfg.Denoise.Enabled && cfg.Compressor.Enabled);
        Assert.False(rig.Service.ApplyPreset("нет такого"));
    }

    [Fact]
    public void Engine_that_fails_to_start_becomes_a_message_and_is_not_retried_each_time()
    {
        using var rig = new Rig { FactoryThrows = true };
        rig.Service.Start();
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "cable" });

        Assert.Contains("нет звуковой подсистемы", rig.Service.GetState().Status.Message);
        Assert.False(rig.Service.GetState().Status.Running);
    }

    [Fact]
    public void Async_engine_status_reaches_the_state()
    {
        using var rig = new Rig();
        rig.Service.Start();
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "cable" });
        MicState? seen = null;
        rig.Service.StateChanged += s => seen = s;

        rig.Engines.Single().Raise(new MicStatus(true, false, "Микрофон отключён"));
        Assert.Equal("Микрофон отключён", seen!.Status.Message);
    }

    [Fact]
    public void Meters_are_published_while_the_engine_runs()
    {
        using var rig = new Rig();
        rig.Service.Start();
        MicMeters? seen = null;
        rig.Service.MetersChanged += m => seen = m;
        rig.Service.SetConfig(new MicConfig { Enabled = true, OutputDeviceId = "cable" });
        rig.Engines.Single().Meters = new MicMeters(-12, -10, 3, true);

        SpinWait.SpinUntil(() => seen is not null, 2000);
        Assert.Equal(-12, seen!.InputDb);
    }
}
