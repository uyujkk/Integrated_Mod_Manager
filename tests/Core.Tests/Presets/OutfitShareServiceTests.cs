using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

public sealed class OutfitShareServiceTests
{
    private static readonly CombinationPresetState[] Mods =
    [
        new(@"Kay\Dress", [new(@"sub\mod.ini", "$hair", @"$\Mods\Dress\sub\mod.ini\hair", "2"), new(@"sub\mod.ini", "$coat", @"$\Mods\Dress\sub\mod.ini\coat", "1.5")]),
        new(@"Weapons\Umbrella", [])
    ];

    private static string Json(string? path = null, string character = "Kay", string version = "1", string format = "imm-outfit", string name = "Rainy")
        => $$"""{"format":"{{format}}","version":{{version}},"name":"{{name}}","character":"{{character}}","game":"","includesPersistentState":false,"mods":[{"relativePath":"{{path ?? "Kay/Dress"}}","values":[]}]}""";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARoundTripKeepsTheOutfit(bool values)
    {
        OutfitShareFile file = OutfitShareService.Parse(OutfitShareService.Serialize("雨天 · Rainy", "Kay", "Sample Game", values, Mods));
        Assert.Equal(("雨天 · Rainy", "Kay", "Sample Game", values), (file.Name, file.Character, file.Game, file.IncludesPersistentState));
        OutfitSharePreview preview = OutfitShareService.Preview(file, "Kay", [@"Kay\Dress", @"Weapons\Umbrella", @"Mia\Coat"], "sample game ");
        Assert.Equal(["Kay/Dress", "Weapons/Umbrella"], preview.Mods.Select(mod => mod.RelativePath));
        Assert.Equal(values ? Mods[0].Values : [], preview.Mods[0].Values);
        Assert.Empty(preview.Missing);
        Assert.True(preview.SameGame);
    }

    // The character's folder has another name on the other computer; the weapons' folder is shared by everyone.
    [Fact]
    public void ForAnotherFolder_OnlyTheCharactersOwnModsMove_AndMissingOnesAreNamed()
    {
        OutfitShareFile file = OutfitShareService.Parse(OutfitShareService.Serialize("Rainy", "Kay", "One", true, Mods));
        OutfitSharePreview preview = OutfitShareService.Preview(file, "凯", [@"凯\Dress"], "Two");
        Assert.Equal(["凯/Dress", "Weapons/Umbrella"], preview.Mods.Select(mod => mod.RelativePath));
        Assert.Equal(["Weapons/Umbrella"], preview.Missing);
        Assert.False(preview.SameGame);
    }

    [Theory]
    [InlineData("C:/Mods/Dress")]
    [InlineData("/Kay/Dress")]
    [InlineData("../Kay/Dress")]
    [InlineData("Kay/../../Dress")]
    [InlineData("Kay/..")]
    [InlineData("Kay")]
    [InlineData("Kay/Dress/deeper")]
    [InlineData("//server/share")]
    [InlineData("Kay/Dress:stream")]
    public void PathsThatLeaveTheRepositoryAreRefused(string path)
        => Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(Json(path)));

    [Theory]
    [InlineData("..")]
    [InlineData("Kay/Dress")]
    [InlineData("C:")]
    [InlineData("")]
    public void ACharacterIsOneFolder(string character) => Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(Json(character: character)));

    [Fact]
    public void AnUnknownVersionSaysSo_AndOtherFilesAreRefused()
    {
        Assert.Equal(2, Assert.Throws<OutfitShareVersionException>(() => OutfitShareService.Parse(Json(version: "2"))).Version);
        Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(Json(version: "0")));
        // A shared combination preset is another kind of file, also in a version of its own.
        Assert.IsNotType<OutfitShareVersionException>(Record.Exception(() => OutfitShareService.Parse(Json(format: "imm-preset-share", version: "2"))));
        Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(PresetShareService.Serialize("Set", "", false, [new(@"Kay\Dress", [])])));
        foreach (string text in new[] { "", "[]", "7", "null", "{", """{"format":"imm-outfit"}""", """{"format":"imm-outfit","format":"imm-outfit","version":1}""" })
            Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(text));
        Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(Json(name: " ")));
    }

    [Fact]
    public void ValuesAreCheckedLikeASharedPresets()
    {
        string json = OutfitShareService.Serialize("Rainy", "Kay", null, true, Mods);
        Assert.Throws<InvalidDataException>(() => OutfitShareService.Parse(json.Replace("\"1.5\"", "\"run = x\"", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => OutfitShareService.Serialize("Rainy", "Kay", null, true, [Mods[0], Mods[0]]));
        Assert.Throws<InvalidDataException>(() => OutfitShareService.Serialize("Rainy", "Kay", null, false, []));
    }
}
