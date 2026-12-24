using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntegratedModManager.Core.Tests;

// External review of PR #200 (8fb2e2a), P2 findings about presets: P2-12, P2-13, P2-14.
public sealed class ExternalReviewPresetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-presets-" + Guid.NewGuid().ToString("N"));
    private string Repository => Path.Combine(_root, "Repository");
    private string Loader => Path.Combine(_root, "Loader");

    private const string Skin = """
        [KeySwap]
        key = VK_F6
        $swapvar = 0,1

        [TextureOverrideBodyPosition]
        hash = 1A2B3C4D
        vb0 = ResourceBodyPosition
        """;

    public ExternalReviewPresetTests()
    {
        Directory.CreateDirectory(Repository);
        Directory.CreateDirectory(Loader);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // P2-12: batch-adding a Mod whose folder name another Mod of the preset has saved a preset the restore then refused.
    [Fact]
    public void DeployedNameClashes_FindsTwoModsDeployedUnderOneName()
    {
        IReadOnlyList<string[]> clashes = CombinationRestorePreviewService.DeployedNameClashes([@"A\Skin", @"B\Other", @"C\skin", @"A\Skin"]);

        string[] clash = Assert.Single(clashes);
        Assert.Equal([@"A\Skin", @"C\skin"], clash);
        Assert.Empty(CombinationRestorePreviewService.DeployedNameClashes([@"A\Skin", @"B\Other"]));
    }

    [Fact]
    public void DeployedNameClashes_MatchesWhatTheRestoreRefuses()
    {
        foreach (string mod in new[] { @"A\Skin", @"B\Skin" })
        {
            Directory.CreateDirectory(Path.Combine(Repository, mod));
            File.WriteAllText(Path.Combine(Repository, mod, "mod.ini"), "x");
        }
        CombinationRestorePreview preview = CombinationRestorePreviewService.Prepare(new CombinationRestoreRequest(
            Repository, Loader, [@"A\Skin", @"B\Skin"], false, false, [], string.Empty));

        Assert.Contains(preview.Issues, issue => issue.Code == CombinationPreviewIssueCode.AmbiguousTargetName);
        Assert.NotEmpty(CombinationRestorePreviewService.DeployedNameClashes([@"A\Skin", @"B\Skin"]));
        string batch = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace", "WorkspacePage.BatchModActions.cs"));
        string add = batch[batch.IndexOf("private async Task AddModsToPresetAsync(", StringComparison.Ordinal)..];
        Assert.True(add.IndexOf("DeployedNameClashes(", StringComparison.Ordinal) is > 0 and var check
            && check < add.IndexOf("profile.ModRelativePaths.Add(relative)", StringComparison.Ordinal));
    }

    // P2-13: a restore into an empty loader folder compared each new Mod only with what was there, so two new Mods that
    // ship the same file, or press the same key, were never reported.
    [Fact]
    public void ConflictsAmong_FindsSharedFilesBetweenModsInstalledTogether()
    {
        string first = Mod("First", ("mod.ini", "[Constants]"), (@"tex\body.dds", "a"), ("preview.png", "p"));
        string second = Mod("Second", ("mod.ini", "[Constants]"), (@"tex\body.dds", "b"), ("preview.png", "p"));
        string third = Mod("Third", (@"tex\other.dds", "c"));

        // Against the empty loader folder, nothing is found.
        Assert.Empty(ModFileConflictDetector.Detect(first, Loader, []));
        Assert.Empty(ModFileConflictDetector.Detect(second, Loader, []));

        List<string> among = ModFileConflictDetector.DetectAmong([first, second, third]);

        Assert.Equal(["First ↔ Second  →  mod.ini", @"First ↔ Second  →  tex\body.dds"], among);
    }

    [Fact]
    public void ConflictsAmong_FindsTheSameHashesAndKeysBetweenModsInstalledTogether()
    {
        string first = Mod("First", ("mod.ini", Skin));
        string second = Mod("Second", ("mod.ini", Skin.Replace("ResourceBodyPosition", "ResourceOther")));
        Mod("Third", ("mod.ini", "[TextureOverrideElse]\nhash = 55556666"));

        Assert.Empty(ModIniConflictDetector.FindConflictsInTarget(first, Loader, []));
        IReadOnlyList<(string Candidate, ModIniConflictSummary Summary)> among =
            ModIniConflictDetector.FindConflictsAmong([first, second, Path.Combine(_root, "Third")]);

        Assert.Contains(among, item => item.Candidate == "First" && item.Summary.InstalledModName == "Second" && item.Summary.Kind == ModIniConflictKind.ResourceHash);
        Assert.Contains(among, item => item.Candidate == "First" && item.Summary.Kind == ModIniConflictKind.Shortcut && item.Summary.Example == "F6");
        Assert.DoesNotContain(among, item => item.Summary.InstalledModName == "Third" || item.Candidate == "Third");
        string combinations = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Combinations", "CombinationRestoreService.cs"));
        Assert.Contains("DetectModFileConflictsAmong(deployment.InstallSources)", combinations, StringComparison.Ordinal);
        Assert.Contains("DetectModIniConflictsAmongSafely(deployment.InstallSources)", combinations, StringComparison.Ordinal);
    }

    // P2-14: a preset save or a shared-preset import whose settings write failed was only logged, and reported done.
    [Fact]
    public void PresetSaveAndImport_SaveStrictlyAndTakeBackTheirChanges()
    {
        string root = ExternalReviewBackupTests.RepositoryRoot();
        string service = File.ReadAllText(Path.Combine(root, "src", "WinUI3", "Services", "Combinations", "CombinationService.cs"));
        string capture = service[service.IndexOf("public async Task<(int Mods, int Parameters)?> CaptureAsync(", StringComparison.Ordinal)..];
        Assert.DoesNotContain("_saveShellConfig();", capture, StringComparison.Ordinal);
        int save = capture.IndexOf("SaveShell(throwOnError: true)", StringComparison.Ordinal);
        Assert.True(save > 0);
        string failed = capture[save..];
        foreach (string undo in new[] { "Profiles.Remove(profile)", "= before;", "SelectedId = selectedBefore;", "repository.PersistentUserIniPath = userIniBefore;" })
            Assert.Contains(undo, failed, StringComparison.Ordinal);

        string combinations = File.ReadAllText(Path.Combine(root, "src", "WinUI3", "Pages", "Workspace", "WorkspacePage.Combinations.cs"));
        string import = combinations[combinations.IndexOf("private async Task ImportPresetShareAsync()", StringComparison.Ordinal)..];
        Assert.DoesNotContain("_host.SaveShellConfig();", import, StringComparison.Ordinal);
        string afterSave = import[import.IndexOf("SaveShell(throwOnError: true)", StringComparison.Ordinal)..];
        foreach (string undo in new[] { "Profiles.Remove(profile)", "SelectedId = selectedBefore;", "_services.Slots.Items.Remove(slot)", "PresetShare.ImportNotSaved" })
            Assert.Contains(undo, afterSave, StringComparison.Ordinal);
        Assert.True(afterSave.IndexOf("PresetShare.ImportNotSaved", StringComparison.Ordinal) < afterSave.IndexOf("PresetShare.Imported", StringComparison.Ordinal));
    }

    // A picture deleted before the settings that name it were saved without it was gone after a failed save, though the
    // preset, slot or outfit came back at the next start. Every place that deletes one saves strictly first.
    [Fact]
    public void PresetPictures_AreDeletedOnlyAfterAStrictSave()
    {
        string source = Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3");
        int checkedCalls = 0;
        foreach (string file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(file);
            if (!text.Contains("DeletePresetPreview(", StringComparison.Ordinal)) continue;
            foreach (InvocationExpressionSyntax call in CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression.ToString().EndsWith("DeletePresetPreview", StringComparison.Ordinal)))
            {
                MethodDeclarationSyntax method = call.Ancestors().OfType<MethodDeclarationSyntax>().First();
                string before = method.ToString()[..(call.SpanStart - method.SpanStart)];
                Assert.True(before.Contains("SaveShell(throwOnError: true)", StringComparison.Ordinal) || before.Contains("SaveOrRevertAsync(", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)}: {method.Identifier} deletes a preset picture without a strict save before it.");
                checkedCalls++;
            }
        }
        Assert.True(checkedCalls >= 7, $"Only {checkedCalls} calls found.");
    }

    private string Mod(string name, params (string RelativePath, string Content)[] files)
    {
        string mod = Path.Combine(_root, name);
        foreach ((string relative, string content) in files)
        {
            string file = Path.Combine(mod, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
        return mod;
    }
}
