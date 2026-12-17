using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;
using TimeTwin.Platform.Windows.Input;
using TimeTwin.Platform.Windows.Shell;
using static TimeTwin.Platform.Windows.Input.KeyClassifier;

namespace TimeTwin.Platform.Windows.Tests;

public class KeyClassifierTests
{
    private static string? Us(int vk, int scan) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)('a' + vk - 0x41)).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        0x20 => " ",
        0xBE => ".",
        0xBA => ":",
        _ => null,
    };

    private static KeyStroke Classify(int vk, ModifierKeys modifiers = ModifierKeys.None, bool up = false, Func<int, int, string?>? translate = null) =>
        KeyClassifier.Classify(vk, 0, false, up, modifiers, translate ?? Us);

    [Fact]
    public void LettersAreCharacters()
    {
        var key = Classify(0x41);

        Assert.Equal(KeyKind.Character, key.Kind);
        Assert.Equal('a', key.Character);
    }

    [Theory]
    [InlineData(0x20, ' ')]
    [InlineData(0xBE, '.')]
    [InlineData(VkReturn, '\r')]
    [InlineData(VkTab, '\t')]
    public void TriggerKeys(int vk, char expected)
    {
        var key = Classify(vk);

        Assert.Equal(KeyKind.Trigger, key.Kind);
        Assert.Equal(expected, key.Character);
    }

    [Theory]
    [InlineData(VkShift, KeyKind.Modifier)]
    [InlineData(VkCapital, KeyKind.Modifier)]
    [InlineData(VkBack, KeyKind.Backspace)]
    [InlineData(VkLeft, KeyKind.Navigation)]
    [InlineData(VkDelete, KeyKind.Navigation)]
    [InlineData(VkEscape, KeyKind.Other)]
    [InlineData(0x70, KeyKind.Other)]
    public void SpecialKeys(int vk, KeyKind expected) => Assert.Equal(expected, Classify(vk).Kind);

    [Fact]
    public void KeyUpIsOther() => Assert.Equal(KeyKind.Other, Classify(0x41, up: true).Kind);

    [Theory]
    [InlineData(ModifierKeys.Ctrl)]
    [InlineData(ModifierKeys.Alt)]
    [InlineData(ModifierKeys.Win)]
    public void ShortcutChordsAreOther(ModifierKeys modifiers) => Assert.Equal(KeyKind.Other, Classify(0x41, modifiers).Kind);

    [Fact]
    public void AltGrCharactersAreTyped()
    {
        var key = Classify(0x45, ModifierKeys.Ctrl | ModifierKeys.Alt | ModifierKeys.AltGr, translate: (_, _) => "€");

        Assert.Equal(KeyKind.Character, key.Kind);
        Assert.Equal('€', key.Character);
    }

    [Fact]
    public void PacketKeysUseTheScanCodeAsTheCharacter()
    {
        var key = KeyClassifier.Classify(VkPacket, 'ü', false, false, ModifierKeys.None, Us);

        Assert.Equal(KeyKind.Character, key.Kind);
        Assert.Equal('ü', key.Character);
    }

    [Fact]
    public void DeadKeysAndControlCharactersAreOther()
    {
        Assert.Equal(KeyKind.Other, Classify(0xDE, translate: (_, _) => null).Kind);
        Assert.Equal(KeyKind.Other, Classify(0x41, translate: (_, _) => "\u0001").Kind);
    }

    [Theory]
    [InlineData(VkV, ModifierKeys.Ctrl, false, PasteChord.CtrlV)]
    [InlineData(VkInsert, ModifierKeys.Shift, false, PasteChord.ShiftInsert)]
    [InlineData(VkV, ModifierKeys.Ctrl | ModifierKeys.Shift, false, null)]
    [InlineData(VkV, ModifierKeys.Ctrl | ModifierKeys.Alt, false, null)]
    [InlineData(VkV, ModifierKeys.Ctrl, true, null)]
    [InlineData(VkV, ModifierKeys.None, false, null)]
    [InlineData(VkC, ModifierKeys.Ctrl, false, null)]
    public void PasteChords(int vk, ModifierKeys modifiers, bool up, PasteChord? expected) =>
        Assert.Equal(expected, PasteChordFor(vk, up, modifiers));
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+V", 0x0003u, 0x56u)]
    [InlineData("ctrl + alt + shift + v", 0x0007u, 0x56u)]
    [InlineData("Win+F12", 0x0008u, 0x7Bu)]
    [InlineData("Ctrl+Alt+Insert", 0x0003u, 0x2Du)]
    [InlineData("Alt+1", 0x0001u, 0x31u)]
    public void ParsesValidHotkeys(string text, uint modifiers, uint key)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(modifiers, hotkey!.Modifiers);
        Assert.Equal(key, hotkey.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("V")]
    [InlineData("Shift+V")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+V+B")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Ctrl+F25")]
    public void RejectsHotkeysThatAreNotValid(string text) => Assert.False(Hotkey.TryParse(text, out _));
}
