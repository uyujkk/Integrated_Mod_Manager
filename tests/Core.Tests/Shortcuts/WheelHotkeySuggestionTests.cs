using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests.Shortcuts;

public sealed class WheelHotkeySuggestionTests
{
    private static string? Choose(string[] enabled, string[] others, params string[] refused)
        => WheelHotkeySuggestion.Choose(enabled, others, chord => !refused.Contains(chord.Label))?.Label;

    [Fact]
    public void TheFirstLetter_IsTaken_WhenNothingUsesIt() => Assert.Equal("Alt+Z", Choose([], []));

    [Theory]
    [InlineData("z")]
    [InlineData("VK_Z")]
    [InlineData("no_modifiers z")]
    [InlineData("ctrl alt z")]
    public void ALetterOfAnEnabledMod_IsNeverSuggested(string key) => Assert.Equal("Alt+X", Choose([key, "VK_UP", "XB_A", ""], []));

    [Fact]
    public void AmongTheRest_TheOneOtherModsUseLeastComesFirst()
    {
        Assert.Equal("Alt+V", Choose(["z"], ["x", "alt x"]));
        // Every letter is used by some Mod: the one used least.
        string[] all = [.. "zxvgbtcnhy".Select(letter => letter.ToString())];
        Assert.Equal("Alt+G", Choose([], [.. all.Where(key => key != "g"), .. all]));
    }

    [Fact]
    public void WhatWindowsOrTheAppRefuses_IsPassedOver()
    {
        Assert.Equal("Alt+V", Choose([], [], "Alt+Z", "Alt+X"));
        Assert.Null(Choose([.. "zxvgbtcnhy".Select(letter => letter.ToString())], []));
    }
}
