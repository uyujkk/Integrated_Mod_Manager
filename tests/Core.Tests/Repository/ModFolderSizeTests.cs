using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Tests.Repository;

public sealed class ModFolderSizeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("imm-size-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void FilesOfInnerFoldersCountToo()
    {
        string textures = Directory.CreateDirectory(Path.Combine(_root, "textures", "body")).FullName;
        File.WriteAllBytes(Path.Combine(_root, "mod.ini"), new byte[10]);
        File.WriteAllBytes(Path.Combine(textures, "body.dds"), new byte[3000]);
        Assert.Equal(new ModFolderSize(2, 3010), ModFolderSize.Of(_root));
    }

    [Fact]
    public void AFolderThatIsGoneIsEmpty() => Assert.Equal(default, ModFolderSize.Of(Path.Combine(_root, "gone")));
}
