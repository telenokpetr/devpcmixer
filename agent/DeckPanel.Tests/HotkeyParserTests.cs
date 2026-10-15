using DeckPanel.Core.Actions;

namespace DeckPanel.Tests;

public class HotkeyParserTests
{
    [Fact]
    public void Common_combinations_are_parsed_in_order()
    {
        var r = HotkeyParser.Parse("Ctrl+Shift+Esc");

        Assert.True(r.Success);
        Assert.Equal(new byte[] { 0x11, 0x10, 0x1B }, r.Keys);
    }

    [Theory]
    [InlineData("ctrl+c", new byte[] { 0x11, 0x43 })]
    [InlineData("CTRL + C", new byte[] { 0x11, 0x43 })]
    [InlineData("Ctrl C", new byte[] { 0x11, 0x43 })]
    [InlineData("Alt+Tab", new byte[] { 0x12, 0x09 })]
    [InlineData("Win+D", new byte[] { 0x5B, 0x44 })]
    [InlineData("F5", new byte[] { 0x74 })]
    [InlineData("f12", new byte[] { 0x7B })]
    [InlineData("F24", new byte[] { 0x87 })]
    [InlineData("Ctrl+1", new byte[] { 0x11, 0x31 })]
    [InlineData("Shift+Delete", new byte[] { 0x10, 0x2E })]
    [InlineData("Media_Play_Pause", new byte[] { 0xB3 })]
    [InlineData("volup", new byte[] { 0xAF })]
    public void Spelling_variants_map_to_the_same_keys(string combo, byte[] expected) =>
        Assert.Equal(expected, HotkeyParser.Parse(combo).Keys);

    [Theory]
    [InlineData("Ctrl+Shift+Escc", "Escc")]       // опечатка не должна превращаться в «Ctrl+Shift»
    [InlineData("Ctrl+Foo", "Foo")]
    [InlineData("F25", "F25")]
    [InlineData("F0", "F0")]
    [InlineData("Ctrl+Ф", "Ф")]
    [InlineData("Ctrl+;", ";")]
    public void An_unknown_key_invalidates_the_whole_combination(string combo, string unknown)
    {
        var r = HotkeyParser.Parse(combo);

        Assert.False(r.Success);
        Assert.Empty(r.Keys);
        Assert.Contains(unknown, r.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("+")]
    [InlineData(" + + ")]
    public void Empty_input_is_an_error(string? combo)
    {
        var r = HotkeyParser.Parse(combo);

        Assert.False(r.Success);
        Assert.NotNull(r.Error);
    }

    [Fact]
    public void Too_many_keys_are_refused()
    {
        var r = HotkeyParser.Parse("A+B+C+D+E+F+G+H+I");

        Assert.False(r.Success);
        Assert.Contains("больше", r.Error);
    }

    [Fact]
    public void Repeated_keys_are_pressed_once()
    {
        Assert.Equal(new byte[] { 0x11, 0x43 }, HotkeyParser.Parse("Ctrl+Ctrl+C").Keys);
    }

    [Theory]
    [InlineData(0x25)] [InlineData(0x26)] [InlineData(0x27)] [InlineData(0x28)]   // стрелки
    [InlineData(0x24)] [InlineData(0x23)] [InlineData(0x21)] [InlineData(0x22)]   // Home, End, PageUp, PageDown
    [InlineData(0x2D)] [InlineData(0x2E)]                                         // Insert, Delete
    [InlineData(0x5B)]                                                            // Win
    public void Navigation_keys_need_the_extended_flag(int vk) =>
        Assert.True(HotkeyParser.IsExtended((byte)vk));

    [Theory]
    [InlineData(0x11)] [InlineData(0x10)] [InlineData(0x12)]   // Ctrl, Shift, Alt
    [InlineData(0x41)] [InlineData(0x1B)] [InlineData(0x0D)] [InlineData(0x20)]
    [InlineData(0x70)]                                          // F1
    public void Ordinary_keys_do_not_get_the_extended_flag(int vk) =>
        Assert.False(HotkeyParser.IsExtended((byte)vk));

    [Fact]
    public void Every_letter_and_digit_has_a_virtual_key()
    {
        for (var c = 'a'; c <= 'z'; c++) Assert.Equal((byte)char.ToUpperInvariant(c), HotkeyParser.VirtualKey(c.ToString()));
        for (var c = '0'; c <= '9'; c++) Assert.Equal((byte)c, HotkeyParser.VirtualKey(c.ToString()));
    }
}
