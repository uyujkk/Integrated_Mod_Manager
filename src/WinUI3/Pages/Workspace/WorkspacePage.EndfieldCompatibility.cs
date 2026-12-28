using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Endfield;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace ModFolderCopier.WinUI;

public sealed partial class WorkspacePage
{
    private bool _endfieldCompatibilityBusy;

    // In the loader's menu of an Endfield repository: a read-only check of every Mod in the library
    // against the EFMI, XXMI DLL and RabbitFX in the loader folder. It never writes.
    private async Task CheckEndfieldCompatibilityAsync()
    {
        if (_endfieldCompatibilityBusy) return;
        WorkspaceRepository? repository = _services.Repositories.Selected;
        if (repository is null || !_services.OnlineSource.IsEndfield(repository)) return;

        string loaderMods = Paths.Target.Trim();
        var mods = _services.Workspace.Characters.All
            .SelectMany(character => character.Children.Select(mod => (Character: character.Name, Mod: mod)))
            .ToList();
        var deployed = new HashSet<string>(
            mods.Where(entry => ModTone(entry.Mod) == ModStateTone.Deployed).Select(entry => entry.Mod.Path),
            StringComparer.OrdinalIgnoreCase);

        _endfieldCompatibilityBusy = true;
        try
        {
            if (repository.IsEff)
            {
                await CheckEffModsAsync(repository, [.. mods.Select(entry => (entry.Character + " · " + entry.Mod.Name, entry.Mod.Path,
                    deployed.Contains(entry.Mod.Path) ? Path.Combine(loaderMods, Path.GetFileName(entry.Mod.Path)) : null))]);
                return;
            }
            (EndfieldLoaderState loader, IReadOnlyList<EndfieldModReport> reports) = await Task.Run(() =>
            {
                EndfieldLoaderState state = EndfieldModCompatibility.ReadLoader(loaderMods, HasIntelGraphicsAdapter());
                return (state, EndfieldModCompatibility.Order(
                    mods.Select(entry => EndfieldModCompatibility.Check(entry.Mod.Path, entry.Character, state))));
            });
            await EndfieldCompatibilityDialog.ShowAsync(_services, loader, reports, deployed);
        }
        finally
        {
            _endfieldCompatibilityBusy = false;
        }
    }

    // The same button for an EFF repository: format, needed Mods, those turned off elsewhere, and what EFF's log says; with
    // the author's tools, once the user has downloaded them, also what the author's own check says.
    private async Task CheckEffModsAsync(WorkspaceRepository repository, IReadOnlyList<(string Name, string Source, string? Deployed)> mods)
    {
        string? library = EffService.CheckLibrary();
        while (true)
        {
            string? refusedToRun = null;
            IReadOnlyList<EffModProblem> problems = await Task.Run(async () =>
            {
                IReadOnlyList<EffModProblem> found = EffModCheck.Check(mods, repository.TargetPath, EffReload.LogBeside(repository.PersistentUserIniPath));
                if (library is null) return found;
                IReadOnlyDictionary<string, string> roots = EffModCheck.Checkable(mods);
                if (roots.Count == 0) return found;
                try
                {
                    IReadOnlyDictionary<string, string> refused = await EffTools.CheckAsync(Environment.ProcessPath!, library, [.. roots.Keys], TimeSpan.FromMinutes(2));
                    return [.. found, .. refused.Select(answer => new EffModProblem(roots[answer.Key], EffModIssue.Refused, answer.Value))];
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    AppLog.LogApplicationIssue("EFF's own check", ex);
                    refusedToRun = ex.Message;
                    return found;
                }
            });
            string text = problems.Count == 0 ? T("Eff.CheckFine", mods.Count)
                : T("Eff.CheckFound", mods.Count, problems.Count) + "\n\n" + string.Join("\n", problems.Select(problem => "• " + problem.Mod + "\n   " + problem.Issue switch
                {
                    EffModIssue.MadeForEfmi => T("Eff.IssueEfmi"),
                    EffModIssue.OldFormat => T("Eff.IssueOldFormat", problem.Detail),
                    EffModIssue.MissingRequirement => T("Eff.IssueMissing", problem.Detail),
                    EffModIssue.TurnedOffElsewhere => T("Eff.IssueTurnedOff"),
                    EffModIssue.CannotBeLinked => T("Eff.IssueCannotBeLinked"),
                    EffModIssue.Refused => T("Eff.IssueRefused", problem.Detail),
                    _ => T("Eff.IssueLeftOut", problem.Detail)
                }));
            text += "\n\n" + (refusedToRun is not null ? T("Eff.FullCheckFailed", refusedToRun) : T(library is null ? "Eff.CheckedQuickly" : "Eff.CheckedFully"));
            if (library is not null)
            {
                await ShowMessageAsync(text, T("Eff.Check"));
                return;
            }
            var dialog = new ContentDialog
            {
                Title = T("Eff.Check"), Content = _services.Dialogs.TextContent(text), PrimaryButtonText = T("Eff.FullCheck"), CloseButtonText = T("Dialogs.OK"),
                DefaultButton = ContentDialogButton.Close
            };
            if (await _services.Dialogs.ShowAsync(dialog) != ContentDialogResult.Primary) return;
            if ((library = await EffToolsDialog.GetAsync(_services)) is null) return;
        }
    }

    // Display adapters are listed under the display device class; Intel's PCI vendor id is 8086.
    // A PC with an Intel GPU beside another one still gets the note, worded for that case.
    private static bool HasIntelGraphicsAdapter()
    {
        const string displayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        try
        {
            using RegistryKey? root = Registry.LocalMachine.OpenSubKey(displayClass);
            if (root is null) return false;
            foreach (string name in root.GetSubKeyNames())
            {
                if (name.Length != 4 || !name.All(char.IsAsciiDigit)) continue;
                try
                {
                    using RegistryKey? adapter = root.OpenSubKey(name);
                    if (adapter?.GetValue("MatchingDeviceId") is string id && id.Contains("ven_8086", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }

        return false;
    }
}
