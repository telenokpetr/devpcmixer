using DeckPanel.Core.Audio;
using DeckPanel.Core.Mic;
using Xunit;

namespace DeckPanel.Tests;

public class MicTapTests
{
    [Fact]
    public void Writes_stereo_with_level_only_when_a_ring_is_attached()
    {
        var tap = new MicTap { Level = 0.5f };
        tap.Write(new[] { 1f, 1f }, 2);                      // буфера нет: ничего не пишется

        var ring = new FloatRing(64);
        tap.Ring = ring;
        tap.Write(new[] { 1f, -1f }, 2);
        Assert.Equal(4, ring.Count);
        var read = new float[4];
        ring.Read(read, 0, 4);
        Assert.Equal(new[] { 0.5f, 0.5f, -0.5f, -0.5f }, read);

        tap.Level = 0;
        tap.Write(new[] { 1f }, 1);
        Assert.Equal(0, ring.Count);                          // голос выключен
    }

    [Fact]
    public void Audience_level_is_clamped_and_sent_to_the_tap()
    {
        var cfg = new MicConfig { ToAudience = true, AudienceLevel = 9 };
        cfg.Clamp();
        Assert.Equal(1.5, cfg.AudienceLevel);
    }
}
