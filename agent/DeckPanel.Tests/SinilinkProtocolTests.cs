using DeckPanel.Core.Audio;

namespace DeckPanel.Tests;

public class SinilinkProtocolTests
{
    private static readonly byte[] Status8 = [0x7e,0x10,0x1f,0x01,0x00,0x08,0,0,0,0,0,0,0,0,0,0xb6];

    [Fact]
    public void Commands_match_the_device_frames()
    {
        Assert.Equal(new byte[] {0x7e,0x05,0x1f,0x00,0xa2}, SinilinkProtocol.ReadVolume());
        Assert.Equal(new byte[] {0x7e,0x0f,0x1d,0x08,0,0,0,0,0,0,0,0,0,0,0xb2}, SinilinkProtocol.SetVolume(8));
    }

    [Fact]
    public void Device_status_and_knob_notifications_expose_only_the_native_volume()
    {
        Assert.True(SinilinkProtocol.TryReadVolume(Status8, out var volume));
        Assert.Equal(8, volume);
        byte[] knob = [0x7e,0x0f,0xc3,0,0,0,8,0,0,0,0,0,0,1,0x58];
        Assert.True(SinilinkProtocol.TryReadVolume(knob, out volume));
        Assert.Equal(8, volume);
    }

    [Fact]
    public void Invalid_checksum_length_command_and_volume_are_not_accepted()
    {
        var bad = Status8.ToArray(); bad[^1]++;
        Assert.False(SinilinkProtocol.TryReadVolume(bad, out _));
        Assert.False(SinilinkProtocol.TryReadVolume(Status8.AsSpan(1), out _));
        Assert.False(SinilinkProtocol.TryReadVolume(SinilinkProtocol.ReadVolume(), out _));
        bad = Status8.ToArray(); bad[5] = 31; bad[^1] = 0xcd;
        Assert.False(SinilinkProtocol.TryReadVolume(bad, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => SinilinkProtocol.SetVolume(31));
        Assert.Throws<ArgumentOutOfRangeException>(() => SinilinkProtocol.ToNative(float.NaN));
    }

    [Fact]
    public void Fragmented_and_coalesced_notifications_recover_after_junk_and_corruption()
    {
        var decoder = new SinilinkVolumeDecoder();
        Assert.Empty(decoder.Feed(new byte[] {0x00,0xff,0x7e,0x02}));
        Assert.Empty(decoder.Feed(Status8.AsSpan(0, 7)));
        Assert.Equal(new[] {8}, decoder.Feed(Status8.AsSpan(7)));
        var corrupt = Status8.ToArray(); corrupt[^1]++;
        Assert.Equal(new[] {8,8}, decoder.Feed(corrupt.Concat(Status8).Concat(Status8).ToArray()));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 30)]
    [InlineData(0.2666667, 8)]
    [InlineData(0.62, 19)]
    public void Percent_scale_maps_to_real_amplifier_steps(float scalar, int native)
        => Assert.Equal(native, SinilinkProtocol.ToNative(scalar));
}
