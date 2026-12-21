using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

// OV-16: replacing a character's Mod takes away only that character's Mods the manager deployed.
public sealed class SameCharacterReplacementTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-same-character-" + Guid.NewGuid().ToString("N"));
    private string Repository => Path.Combine(_root, "repo");
    private string Loader => Path.Combine(_root, "loader");

    public SameCharacterReplacementTests()
    {
        Directory.CreateDirectory(Repository);
        Directory.CreateDirectory(Loader);
    }

    public void Dispose()
    {
        foreach (string directory in Directory.Exists(Loader) ? Directory.EnumerateDirectories(Loader) : [])
            if (DirectoryLinkDeployment.IsDirectoryLink(directory)) DirectoryLinkDeployment.RemoveLink(directory);
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Mod(string character, string name)
    {
        string path = Path.Combine(Repository, character, name);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "mod.ini"), name);
        return path;
    }

    private string Deployed(string mod) => Path.GetFullPath(ModDeploymentLayout.DeployedPath(Loader, mod));

    private void Copy(string mod)
    {
        Directory.CreateDirectory(Deployed(mod));
        File.WriteAllText(Path.Combine(Deployed(mod), "mod.ini"), Path.GetFileName(mod));
    }

    [Fact]
    public void TheCharactersLinksAndOwnedCopiesAreReplaced_OtherCharactersAndWeaponsStay()
    {
        string a = Mod("Hero", "OutfitA"), b = Mod("Hero", "OutfitB"), c = Mod("Hero", "OutfitC");
        string weapon = Mod("Hero Weapons", "Sword"), other = Mod("Friend", "Coat");
        DirectoryLinkDeployment.CreateJunction(Deployed(a), a);
        Copy(c);
        Copy(weapon);
        DirectoryLinkDeployment.CreateJunction(Deployed(other), other);

        SameCharacterReplacement found = SameCharacterReplacement.Find(b, Repository, Loader, (_, _) => true);

        Assert.Equal(new[] { Deployed(a), Deployed(c) }.Order(StringComparer.OrdinalIgnoreCase), found.Replace);
        Assert.Empty(found.Unclear);
    }

    [Fact]
    public void AFolderTheManagerDoesNotOwn_OrALinkElsewhere_IsKeptAndNamed()
    {
        string a = Mod("Hero", "OutfitA"), b = Mod("Hero", "OutfitB"), c = Mod("Hero", "OutfitC");
        string elsewhere = Mod("Friend", "Coat");
        Copy(a);
        DirectoryLinkDeployment.CreateJunction(Deployed(c), elsewhere);
        var asked = new List<string>();

        SameCharacterReplacement found = SameCharacterReplacement.Find(b, Repository, Loader, (source, deployed) =>
        {
            asked.Add(source);
            return false;
        });

        Assert.Empty(found.Replace);
        Assert.Equal(new[] { Deployed(a), Deployed(c) }.Order(StringComparer.OrdinalIgnoreCase), found.Unclear);
        // Only a real folder is asked about; a link is judged by where it points.
        Assert.Equal([Path.GetFullPath(a)], asked);
    }

    [Fact]
    public void ForTheOriginalLook_EveryDeployedModOfTheCharacterIsTaken()
    {
        string a = Mod("Hero", "OutfitA"), b = Mod("Hero", "OutfitB");
        string weapon = Mod("Hero Weapons", "Sword");
        DirectoryLinkDeployment.CreateJunction(Deployed(a), a);
        Copy(b);
        Copy(weapon);

        SameCharacterReplacement found = SameCharacterReplacement.FindAll(Path.Combine(Repository, "Hero"), Repository, Loader, (_, _) => true);

        Assert.Equal(new[] { Deployed(a), Deployed(b) }.Order(StringComparer.OrdinalIgnoreCase), found.Replace);
        Assert.Throws<InvalidOperationException>(() => SameCharacterReplacement.FindAll(Repository, Repository, Loader, (_, _) => true));
    }

    [Fact]
    public void NothingDeployed_ReplacesNothing()
    {
        string b = Mod("Hero", "OutfitB");
        Mod("Hero", "OutfitA");

        SameCharacterReplacement found = SameCharacterReplacement.Find(b, Repository, Loader, (_, _) => true);

        Assert.Empty(found.Replace);
        Assert.Empty(found.Unclear);
    }

    [Fact]
    public void AModOutsideACharacterFolder_HasNoGroup_SoNothingIsCleared()
    {
        string loose = Path.Combine(Repository, "Loose");
        Directory.CreateDirectory(loose);

        Assert.Throws<InvalidOperationException>(() => SameCharacterReplacement.Find(loose, Repository, Loader, (_, _) => true));
    }
}
