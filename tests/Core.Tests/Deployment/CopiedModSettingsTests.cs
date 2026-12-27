using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

public sealed class CopiedModSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "imm-kept-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly CopiedModSettings _store;

    public CopiedModSettingsTests() => _store = new(Path.Combine(_root, "store"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A copy as the app makes it: the library's files, then what is kept.
    private (string Folder, CopiedSettingsResult Result) Copy(params (string Path, string Text)[] library)
    {
        string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        foreach ((string path, string text) in library)
        {
            string file = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        return (folder, _store.PutInto("repo", @"Si\Coat", folder));
    }

    [Fact]
    public void AnIniChangedInTheCopyIsBackInTheNextOne()
    {
        (string first, _) = Copy(("coat.ini", "key = 1"), (@"sub\other.ini", "x"), ("a.buf", "b"));
        File.WriteAllText(Path.Combine(first, "coat.ini"), "key = 2");
        File.WriteAllText(Path.Combine(first, "mine.ini"), "new");
        Assert.Equal(2, _store.Keep("repo", @"Si\Coat", first));

        (string second, CopiedSettingsResult result) = Copy(("coat.ini", "key = 1"), (@"sub\other.ini", "x"), ("a.buf", "b"));
        Assert.Equal(["coat.ini", "mine.ini"], result.Put.Order());
        Assert.Empty(result.NotPut);
        Assert.Equal("key = 2", File.ReadAllText(Path.Combine(second, "coat.ini")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(second, "mine.ini")));
        Assert.Equal("x", File.ReadAllText(Path.Combine(second, "sub", "other.ini")));

        // Disabled again untouched: still the user's.
        Assert.Equal(2, _store.Keep("repo", @"Si\Coat", second));
        Assert.Equal(2, Copy(("coat.ini", "key = 1")).Result.Put.Count);
    }

    [Fact]
    public void AnUpdatedModKeepsItsOwnFileAndTheUsersIsNotLost()
    {
        (string first, _) = Copy(("coat.ini", "key = 1"));
        File.WriteAllText(Path.Combine(first, "coat.ini"), "key = 2");
        _store.Keep("repo", @"Si\Coat", first);

        (string updated, CopiedSettingsResult result) = Copy(("coat.ini", "version 2, key = 1"));
        Assert.Equal(["coat.ini"], result.NotPut);
        Assert.Equal("version 2, key = 1", File.ReadAllText(Path.Combine(updated, "coat.ini")));
        // Disabling the updated copy as it is does not throw the user's file away.
        Assert.Equal(0, _store.Keep("repo", @"Si\Coat", updated));
        Assert.Equal("key = 2", File.ReadAllText(Path.Combine(_store.FilesOf("repo", @"Si\Coat"), "coat.ini")));
    }

    [Fact]
    public void ALibraryUpdatedWhileTheCopyIsInUseIsNotTakenForAnEdit()
    {
        (string old, _) = Copy(("coat.ini", "version 1"));
        // The library is at version 2 by now; the copy still holds version 1, untouched.
        Assert.Equal(0, _store.Keep("repo", @"Si\Coat", old));
        (string next, CopiedSettingsResult result) = Copy(("coat.ini", "version 2"));
        Assert.Empty(result.Put);
        Assert.Equal("version 2", File.ReadAllText(Path.Combine(next, "coat.ini")));
    }

    [Fact]
    public void AFilePutBackToTheOriginalIsNoLongerKept()
    {
        (string first, _) = Copy(("coat.ini", "key = 1"));
        File.WriteAllText(Path.Combine(first, "coat.ini"), "key = 2");
        _store.Keep("repo", @"Si\Coat", first);
        (string second, _) = Copy(("coat.ini", "key = 1"));
        File.WriteAllText(Path.Combine(second, "coat.ini"), "key = 1");
        Assert.Equal(0, _store.Keep("repo", @"Si\Coat", second));
        Assert.Empty(Copy(("coat.ini", "key = 1")).Result.Put);
    }

    [Fact]
    public void ACopyFromBeforeThisWasNotedIsLeftAlone()
    {
        string old = Directory.CreateDirectory(Path.Combine(_root, "old")).FullName;
        File.WriteAllText(Path.Combine(old, "coat.ini"), "unknown origin");
        Assert.Equal(0, _store.Keep("repo", @"Si\Coat", old));
        Assert.False(Directory.Exists(Path.Combine(_store.Folder, "repo")));
    }

    [Fact]
    public void RepositoriesAndModsAreApart()
    {
        (string first, _) = Copy(("coat.ini", "key = 1"));
        File.WriteAllText(Path.Combine(first, "coat.ini"), "key = 2");
        _store.Keep("repo", @"Si\Coat", first);
        string other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, "coat.ini"), "key = 1");
        Assert.Empty(_store.PutInto("another", @"Si\Coat", other).Put);
        Assert.Empty(_store.PutInto("repo", @"Si\Dress", other).Put);
        Assert.Throws<InvalidDataException>(() => _store.PutInto("repo", @"..\..\Coat", other));
    }
}
