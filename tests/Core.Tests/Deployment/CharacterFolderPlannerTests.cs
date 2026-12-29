using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

public sealed class CharacterFolderPlannerTests : IDisposable
{
    private const string Root = @"D:\Mods";
    private static readonly string[] Perlica = ["Perlica", "佩丽卡"];
    private readonly string temp = Path.Combine(Path.GetTempPath(), "imm-character-folders", Guid.NewGuid().ToString("N"));

    private static string[] Folders(params string[] names) => names.Select(name => Path.Combine(Root, name)).ToArray();

    private static CharacterFolderPlan Plan(string[] folders, string[]? files = null, string[]? aliases = null,
        string? character = "Perlica", string? zh = "佩丽卡", string? en = "Perlica", bool uiChinese = true)
        => CharacterFolderPlanner.Plan(Root, folders, files ?? [], aliases ?? Perlica, character, zh, en, uiChinese);

    [Theory]
    [InlineData("佩丽卡")]
    [InlineData("Perlica")]
    [InlineData("perlica mods")]
    public void ExistingChineseEnglishOrAliasFolderIsReused(string existing)
    {
        var plan = Plan(Folders("莱万汀", existing));
        Assert.Equal(CharacterFolderAction.UseExisting, plan.Action);
        Assert.Equal(Path.Combine(Root, existing), plan.Path);
    }

    [Fact]
    public void MissingFolderIsCreatedInTheRepositoryNamingLanguage()
    {
        Assert.Equal(Path.Combine(Root, "佩丽卡"), Plan(Folders("莱万汀", "祀")).Path);
        Assert.Equal(Path.Combine(Root, "Perlica"), Plan(Folders("Laevatain", "Si"), uiChinese: true).Path);
        Assert.Equal(CharacterFolderAction.Create, Plan(Folders("莱万汀")).Action);
    }

    [Fact]
    public void EmptyRepositoryFollowsTheInterfaceLanguage()
    {
        Assert.Equal(Path.Combine(Root, "佩丽卡"), Plan([], uiChinese: true).Path);
        Assert.Equal(Path.Combine(Root, "Perlica"), Plan([], uiChinese: false).Path);
        // Hidden and disabled folders do not decide the language.
        Assert.Equal(Path.Combine(Root, "Perlica"), Plan(Folders(".imm-cache", "DISABLED-旧"), uiChinese: false).Path);
    }

    [Theory]
    [InlineData(new[] { "Perlica A", "Perlica B" }, CharacterFolderReason.Ambiguous)]
    public void UncertainRepositoriesAskTheUser(string[] names, CharacterFolderReason reason)
    {
        var plan = Plan(Folders(names));
        Assert.Equal(CharacterFolderAction.AskUser, plan.Action);
        Assert.Equal(reason, plan.Reason);
        Assert.Null(plan.Path);
    }

    [Fact]
    public void NonCharacterCategoryAndUtilityFoldersDoNotTriggerMixedLanguage()
    {
        // Chinese repo containing English utility/category folders created by IMM (UI, Weapons, Other, Tools).
        var zhPlan = Plan(Folders("莱万汀", "UI", "Weapons", "Other", "Tools"));
        Assert.Equal(CharacterFolderAction.Create, zhPlan.Action);
        Assert.Equal(Path.Combine(Root, "佩丽卡"), zhPlan.Path);

        // English repo containing Chinese utility folders (其他, 实体).
        var enPlan = Plan(Folders("Laevatain", "其他", "实体"), uiChinese: true);
        Assert.Equal(CharacterFolderAction.Create, enPlan.Action);
        Assert.Equal(Path.Combine(Root, "Perlica"), enPlan.Path);

        // Dynamic game-specific category folder names passed from OnlineCategoryIndex are also ignored.
        var dynamicPlan = CharacterFolderPlanner.Plan(
            Root,
            Folders("莱万汀", "Vehicles"),
            [],
            Perlica,
            "Perlica",
            "佩丽卡",
            "Perlica",
            interfaceIsChinese: true,
            nonCharacterFolderNames: ["Vehicles"]);
        Assert.Equal(CharacterFolderAction.Create, dynamicPlan.Action);
        Assert.Equal(Path.Combine(Root, "佩丽卡"), dynamicPlan.Path);

        // Repository containing only non-character category folders falls back to the interface language.
        Assert.Equal(Path.Combine(Root, "佩丽卡"), Plan(Folders("UI", "Weapons"), uiChinese: true).Path);
        Assert.Equal(Path.Combine(Root, "Perlica"), Plan(Folders("UI", "Weapons"), uiChinese: false).Path);
    }

    [Theory]
    [InlineData(new[] { "伊冯", "庄方怡", "提弗洛斯", "祀", "Arcane", "Liino" }, false, "佩丽卡")]
    [InlineData(new[] { "祀", "Arcane", "Liino" }, true, "Perlica")]
    [InlineData(new[] { "祀", "Arcane" }, true, "佩丽卡")]
    [InlineData(new[] { "祀", "Arcane" }, false, "Perlica")]
    public void ARepositoryWithBothKindsOfNamesStillGetsANewFolder(string[] names, bool uiChinese, string expected)
    {
        var plan = Plan(Folders(names), uiChinese: uiChinese);
        Assert.Equal((CharacterFolderAction.Create, Path.Combine(Root, expected)), (plan.Action, plan.Path));
    }

    [Fact]
    public void ClearMajorityNamingLanguageWinsOverIsolatedOtherScriptFolder()
    {
        // 3 Chinese character folders + 1 English folder => Chinese majority (3:1).
        var zhMajority = Plan(Folders("莱万汀", "祀", "余烬", "Laevatain"), uiChinese: false);
        Assert.Equal(CharacterFolderAction.Create, zhMajority.Action);
        Assert.Equal(Path.Combine(Root, "佩丽卡"), zhMajority.Path);

        // 3 English character folders + 1 Chinese folder => English majority (3:1).
        var enMajority = Plan(Folders("Laevatain", "Ember", "Avywenna", "莱万汀"), uiChinese: true);
        Assert.Equal(CharacterFolderAction.Create, enMajority.Action);
        Assert.Equal(Path.Combine(Root, "Perlica"), enMajority.Path);

        // Trailing slashes on folder paths do not misclassify Chinese folders as English.
        var trailingSlash = Plan([Path.Combine(Root, "莱万汀") + Path.DirectorySeparatorChar]);
        Assert.Equal(Path.Combine(Root, "佩丽卡"), trailingSlash.Path);
    }

    [Theory]
    [InlineData(null, CharacterFolderReason.UnknownCharacter)]
    [InlineData("Perlica & Akekuri", CharacterFolderReason.MultipleCharacters)]
    [InlineData("佩丽卡、余烬", CharacterFolderReason.MultipleCharacters)]
    public void UnknownOrMultipleCharactersAskTheUser(string? character, CharacterFolderReason reason)
        => Assert.Equal(reason, Plan(Folders("莱万汀"), character: character).Reason);

    [Fact]
    public void NoAliasesMeansUnknownCharacter()
        => Assert.Equal(CharacterFolderReason.UnknownCharacter, Plan(Folders("莱万汀"), aliases: []).Reason);

    [Fact]
    public void ACharacterWithoutANameInTheRepositoryLanguageGetsItsOtherName()
    {
        Assert.Equal(Path.Combine(Root, "Perlica"), Plan(Folders("莱万汀"), zh: null).Path);
        Assert.Equal(Path.Combine(Root, "佩丽卡"), Plan(Folders("Laevatain"), en: " ").Path);
        Assert.Equal(CharacterFolderReason.NoNameInLanguage, Plan(Folders("莱万汀"), zh: null, en: null).Reason);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("a/b")]
    [InlineData("name.")]
    [InlineData("a*b")]
    [InlineData("LPT1")]
    public void InvalidNamesAreNeverProposed(string name)
        => Assert.Equal(CharacterFolderReason.InvalidName, Plan([], en: name, uiChinese: false).Reason);

    [Fact]
    public void ASameNamedFileBlocksCreation()
        => Assert.Equal(CharacterFolderReason.NameConflict, Plan(Folders("莱万汀"), files: ["佩丽卡"]).Reason);

    [Fact]
    public void AModBesideTheCharactersIsNotTakenForOne()
    {
        string Folder(string name, string? file = null)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, name)).FullName;
            if (file is not null) File.WriteAllText(Path.Combine(folder, file), "x");
            return folder;
        }
        string other = Folder("祀"), avatar = Folder("Arcane", ".imm_avatar.png");
        Folder("Perlica - Coat", "preview.jpg");
        Folder("Perlica Hat", "mod.ini");
        string[] found = CharacterFolderPlanner.CharacterFolders(Directory.GetDirectories(temp), Perlica);
        Assert.Equal(new[] { avatar, other }.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
        Assert.Equal(CharacterFolderAction.Create, CharacterFolderPlanner.Plan(temp, found, [], Perlica, "Perlica", "佩丽卡", "Perlica", true).Action);
        // A folder with exactly the character's name is the character's, whatever is in it.
        string own = Folder("Perlica", "mod.ini");
        Assert.Contains(own, CharacterFolderPlanner.CharacterFolders(Directory.GetDirectories(temp), Perlica));
    }

    [Fact]
    public void CreatePlannedFolderCreatesOnceAndReusesExisting()
    {
        Directory.CreateDirectory(temp);
        string planned = Path.Combine(temp, "佩丽卡");
        Assert.Equal(planned, CharacterFolderPlanner.CreatePlannedFolder(temp, planned));
        File.WriteAllText(Path.Combine(planned, "keep.txt"), "user file");
        // A concurrent download for the same character simply reuses it.
        Assert.Equal(planned, CharacterFolderPlanner.CreatePlannedFolder(temp, planned));
        Assert.True(File.Exists(Path.Combine(planned, "keep.txt")));
    }

    [Fact]
    public void CreatePlannedFolderRefusesOutsideTheRepositoryFilesAndLinks()
    {
        Directory.CreateDirectory(temp);
        Assert.Throws<IOException>(() => CharacterFolderPlanner.CreatePlannedFolder(temp, Path.Combine(temp, "a", "b")));
        Assert.Throws<IOException>(() => CharacterFolderPlanner.CreatePlannedFolder(temp, Path.Combine(temp, "..", "outside")));
        File.WriteAllText(Path.Combine(temp, "taken"), "file");
        Assert.Throws<IOException>(() => CharacterFolderPlanner.CreatePlannedFolder(temp, Path.Combine(temp, "taken")));
        string target = Path.Combine(temp, "elsewhere");
        Directory.CreateDirectory(target);
        DirectoryLinkDeployment.CreateJunction(Path.Combine(temp, "linked"), target);
        try { Assert.Throws<IOException>(() => CharacterFolderPlanner.CreatePlannedFolder(temp, Path.Combine(temp, "linked"))); }
        finally { DirectoryLinkDeployment.RemoveLink(Path.Combine(temp, "linked")); }
        Assert.Throws<DirectoryNotFoundException>(() => CharacterFolderPlanner.CreatePlannedFolder(Path.Combine(temp, "missing"), Path.Combine(temp, "missing", "x")));
    }

    public void Dispose() { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
}
