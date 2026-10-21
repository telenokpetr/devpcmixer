using DeckPanel.Core.Hardware;
using Xunit;

namespace DeckPanel.Tests;

public class HardwareMicTests
{
    [Fact]
    public void Mic_line_is_decoded_into_samples()
    {
        short[] source = { 0, 1000, -1000, short.MaxValue, short.MinValue };
        var bytes = new byte[source.Length * 2];
        Buffer.BlockCopy(source, 0, bytes, 0, bytes.Length);

        var cmd = HardwareProtocol.ParseLine("MIC " + Convert.ToBase64String(bytes));

        Assert.Equal(HardwareCommandType.MicFrame, cmd.Type);
        Assert.Equal(source, cmd.Samples);
    }

    [Theory]
    [InlineData("MIC")]
    [InlineData("MIC !!!not-base64!!!")]
    [InlineData("MIC AAAA")]                          // 3 байта: нечётная длина
    public void Broken_mic_lines_are_ignored(string line) => Assert.Equal(HardwareCommandType.Unknown, HardwareProtocol.ParseLine(line).Type);

    [Fact]
    public void Oversized_frame_is_rejected() =>
        Assert.Null(HardwareMic.DecodeFrame(Convert.ToBase64String(new byte[3000])));

    [Fact]
    public void Upsampling_gives_six_values_per_sample_with_gain_and_no_clipping()
    {
        float previous = 0;
        var stereo = HardwareMic.ToStereo48k(new short[] { 16384, 16384 }, 0, ref previous);
        Assert.Equal(12, stereo.Length);
        Assert.Equal(0.5f, stereo[4], 3);                 // третий отсчёт 48 кГц первого входного: достигает значения
        Assert.Equal(stereo[0], stereo[1]);               // левый и правый одинаковы

        previous = 0;
        var loud = HardwareMic.ToStereo48k(new short[] { 30000, 30000, 30000 }, 30, ref previous);
        Assert.All(loud, v => Assert.InRange(v, -1f, 1f));
    }

    [Fact]
    public async Task Mic_frames_do_not_reach_the_mixer()
    {
        var (state, mixer, actions, _) = HardwareProtocolTests.CreateSetup();
        var cmd = HardwareProtocol.ParseLine("MIC " + Convert.ToBase64String(new byte[64]));
        Assert.Null(await HardwareProtocol.ExecuteCommandAsync(cmd, state, mixer, actions));
    }
}
