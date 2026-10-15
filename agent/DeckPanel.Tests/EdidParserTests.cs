using System.Text;
using DeckPanel.Core.Monitors;

namespace DeckPanel.Tests;

public class EdidParserTests
{
    /// <summary>Собирает корректный блок EDID с заданным именем монитора и производителем.</summary>
    private static byte[] Build(string? name, string manufacturer = "SNY", bool fixChecksum = true)
    {
        var edid = new byte[128];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(edid, 0);

        var m = manufacturer.Select(c => c - 'A' + 1).ToArray();
        var packed = (m[0] << 10) | (m[1] << 5) | m[2];
        edid[8] = (byte)(packed >> 8);
        edid[9] = (byte)(packed & 0xFF);

        // дескриптор 0 (смещение 54) занят настройкой тайминга: первые два байта ненулевые
        edid[54] = 0x01; edid[55] = 0x1D;
        if (name is not null)
        {
            var d = 72; // дескриптор 1
            edid[d + 3] = 0xFC;
            var bytes = Encoding.ASCII.GetBytes(name.Length < 13 ? name + "\n" : name);
            for (var i = 0; i < 13; i++) edid[d + 5 + i] = i < bytes.Length ? bytes[i] : (byte)0x20;
        }

        if (fixChecksum)
        {
            var sum = 0;
            for (var i = 0; i < 127; i++) sum += edid[i];
            edid[127] = (byte)((256 - (sum & 0xFF)) & 0xFF);
        }
        return edid;
    }

    [Theory]
    [InlineData("SONY TV")]
    [InlineData("SmartGlasses")]
    [InlineData("DELL U2720Q")]
    [InlineData("A")]
    public void Monitor_name_is_read_from_the_descriptor(string name) =>
        Assert.Equal(name, EdidParser.TryGetMonitorName(Build(name)));

    [Fact]
    public void Name_that_fills_all_thirteen_bytes_is_read_without_a_terminator() =>
        Assert.Equal("ABCDEFGHIJKLM", EdidParser.TryGetMonitorName(Build("ABCDEFGHIJKLM")));

    [Fact]
    public void Edid_without_a_name_descriptor_gives_null() =>
        Assert.Null(EdidParser.TryGetMonitorName(Build(null)));

    [Fact]
    public void Name_descriptor_in_any_of_the_four_slots_is_found()
    {
        var edid = Build(null);
        var slot = 108; // последний дескриптор
        edid[slot + 3] = 0xFC;
        var bytes = Encoding.ASCII.GetBytes("LAST SLOT\n");
        for (var i = 0; i < 13; i++) edid[slot + 5 + i] = i < bytes.Length ? bytes[i] : (byte)0x20;
        var sum = 0;
        edid[127] = 0;
        for (var i = 0; i < 127; i++) sum += edid[i];
        edid[127] = (byte)((256 - (sum & 0xFF)) & 0xFF);

        Assert.Equal("LAST SLOT", EdidParser.TryGetMonitorName(edid));
    }

    [Fact]
    public void Non_printable_bytes_are_dropped()
    {
        var edid = Build("OK");
        edid[72 + 5 + 4] = 0x07; // управляющий символ внутри строки
        var sum = 0;
        edid[127] = 0;
        for (var i = 0; i < 127; i++) sum += edid[i];
        edid[127] = (byte)((256 - (sum & 0xFF)) & 0xFF);

        var name = EdidParser.TryGetMonitorName(edid);

        Assert.NotNull(name);
        Assert.DoesNotContain('\a', name!);
    }

    [Fact]
    public void Broken_checksum_is_rejected() =>
        Assert.Null(EdidParser.TryGetMonitorName(Build("SONY TV", fixChecksum: false)));

    [Fact]
    public void Wrong_header_is_rejected()
    {
        var edid = Build("SONY TV");
        edid[1] = 0x00;
        Assert.Null(EdidParser.TryGetMonitorName(edid));
    }

    [Fact]
    public void Short_or_missing_data_is_rejected()
    {
        Assert.Null(EdidParser.TryGetMonitorName(null));
        Assert.Null(EdidParser.TryGetMonitorName(Array.Empty<byte>()));
        Assert.Null(EdidParser.TryGetMonitorName(new byte[64]));
    }

    [Theory]
    [InlineData("SNY")]
    [InlineData("GSM")]
    [InlineData("TCL")]
    public void Manufacturer_code_is_decoded(string code) =>
        Assert.Equal(code, EdidParser.TryGetManufacturer(Build("X", code)));

    [Fact]
    public void Invalid_manufacturer_letters_give_null()
    {
        var edid = Build("X");
        edid[8] = 0; edid[9] = 0; // коды 0 не соответствуют буквам
        var sum = 0;
        edid[127] = 0;
        for (var i = 0; i < 127; i++) sum += edid[i];
        edid[127] = (byte)((256 - (sum & 0xFF)) & 0xFF);

        Assert.Null(EdidParser.TryGetManufacturer(edid));
    }
}
