using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class CharacterNameReaderTests
{
    private static readonly Dictionary<string, IReadOnlyList<string>> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Alpha"] = ["Alpha", "阿尔法"],
        ["庄方怡"] = ["庄方怡", "Zhuang"],
        ["Kay"] = ["Kay"],
        ["Kaya"] = ["Kaya"],
        ["Bellatrix"] = ["Bellatrix", "贝拉特里克斯"]
    };

    [Theory]
    [InlineData("庄 方 怡", "庄方怡", true)]              // spaces between Chinese characters
    [InlineData("Lv.80 阿尔法 HP 12000", "Alpha", true)]  // the name among other HUD text
    [InlineData("ALPHA", "Alpha", true)]                   // case
    [InlineData("Kaya", "Kaya", true)]                     // the longer name, not also "Kay"
    [InlineData("Kay  Lv.20", "Kay", true)]
    [InlineData("庄方恰", "庄方怡", false)]               // one misread glyph
    [InlineData("Bel1atrix", "Bellatrix", false)]          // one misread letter in a longer name
    [InlineData("贝拉特里克期", "Bellatrix", false)]
    public void TheNamedCharacterIsFound(string text, string role, bool exact)
    {
        CharacterNameMatch? match = CharacterNameReader.Find(text, Names);
        Assert.NotNull(match);
        Assert.Equal(role, match.Role);
        Assert.Equal(exact, match.Exact);
    }

    [Theory]
    [InlineData("")]
    [InlineData("HP 12000 Lv.80")]
    [InlineData("okay")]                 // "Kay" only as part of a word
    [InlineData("Kai")]                  // short Latin names must be read exactly
    [InlineData("Alpha 庄方怡")]         // two characters at once
    public void NoOrAmbiguousTextGivesNoCharacter(string text)
    {
        Assert.Null(CharacterNameReader.Find(text, Names));
    }

    // Names of one Chinese character: read alone, once or twice (as HudTextFinder draws it), but not inside other text.
    [Theory]
    [InlineData("诀 诀", "Arcane")]
    [InlineData("0\n诀 诀\nLv.80", "Arcane")]
    [InlineData("诀", "Arcane")]
    [InlineData("秘诀", null)]
    [InlineData("诀 一", null)]
    [InlineData("诀 诀\n祀 祀", null)]
    public void ANameOfOneCharacter_IsReadOnlyByItself(string text, string? role)
    {
        var names = new Dictionary<string, IReadOnlyList<string>> { ["Arcane"] = CharacterNameReader.NamesOf("诀", null), ["Si"] = CharacterNameReader.NamesOf("祀", null) };
        Assert.Equal(role, CharacterNameReader.Find(text, names)?.Role);
    }

    // Review finding 19: a shared alias is ambiguous whichever character is listed first, and a Latin name is not
    // read inside another word.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASharedNameIsAmbiguousInEitherOrder(bool reversed)
    {
        var first = new KeyValuePair<string, IReadOnlyList<string>>("A", ["Alice"]);
        var second = new KeyValuePair<string, IReadOnlyList<string>>("B", ["Alice"]);
        var names = new Dictionary<string, IReadOnlyList<string>>(reversed ? [second, first] : [first, second]);
        Assert.Null(CharacterNameReader.Find("Alice", names));
        Assert.Null(CharacterNameReader.Find("Alise", names));
    }

    [Theory]
    [InlineData("malice", null)]
    [InlineData("Malice Lv.20", null)]
    [InlineData("Alise Lv.20", "A")]         // one misread letter, as a word
    [InlineData("Ali ce", "A")]              // a word split in two
    [InlineData("Zhuang Fangyl", "Z")]       // a name of two words, one letter misread
    public void ALatinNameIsReadOnlyAsWholeWords(string text, string? role)
    {
        var names = new Dictionary<string, IReadOnlyList<string>> { ["A"] = ["Alice"], ["Z"] = ["Zhuang Fangyi"] };
        Assert.Equal(role, CharacterNameReader.Find(text, names)?.Role);
    }

    [Fact]
    public void ThreeWrongReadingsInARowDoNotPickACharacter()
    {
        var names = new Dictionary<string, IReadOnlyList<string>> { ["A"] = ["Alice"] };
        var confirmation = new CharacterConfirmation();
        string? picked = null;
        for (int i = 0; i < CharacterConfirmation.Needed; i++)
            picked = confirmation.Observe(CharacterNameReader.Find("malice", names)?.Role);
        Assert.Null(picked);
    }

    [Fact]
    public void ADroppedGlyphIsOneEditButTwoAreNot()
    {
        Assert.Equal("庄方怡", CharacterNameReader.Find("庄方", Names)?.Role);
        Assert.Null(CharacterNameReader.Find("庄", Names));
    }

    [Fact]
    public void AnExactReadingWinsOverANearOne()
    {
        // "Alpha" exactly and "庄方恰" nearly: the exact one is the answer.
        Assert.Equal("Alpha", CharacterNameReader.Find("Alpha 庄方恰", Names)?.Role);
    }

    [Fact]
    public void NamesComeFromTheFolderAndTheCatalog()
    {
        var character = new OnlineCharacterOption
        {
            Key = "Zhuang", DisplayNameZh = "庄方怡", DisplayNameEn = "Zhuang Fangyi", Aliases = ["庄", "ZFY", "Zhuang"]
        };
        Assert.Equal(["Fangyi", "Zhuang", "庄方怡", "Zhuang Fangyi", "ZFY"], CharacterNameReader.NamesOf("Fangyi", character));
        // An alias of one letter is never a name to look for; a Latin name needs three.
        Assert.Equal(["Fangyi"], CharacterNameReader.NamesOf("Fangyi", new OnlineCharacterOption { Key = "F", Aliases = ["Fy"] }));
    }

    [Fact]
    public void ACharacterCountsAfterThreeReadingsInARow()
    {
        var confirmation = new CharacterConfirmation();
        Assert.Null(confirmation.Observe("A"));
        Assert.Null(confirmation.Observe("A"));
        Assert.Equal("A", confirmation.Observe("A"));
        Assert.Null(confirmation.Observe("B"));
        Assert.Null(confirmation.Observe(null));
        Assert.Null(confirmation.Observe("B"));
        Assert.Null(confirmation.Observe("B"));
        Assert.Equal("B", confirmation.Observe("B"));
    }
}
