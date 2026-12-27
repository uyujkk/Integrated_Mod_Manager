using IntegratedModManager.Core.Eff;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// What an Endfield repository still needs, above its Mods: EFF not (rightly) in the game yet, or Mods waiting since the
// other loader took over. One notice at a time, the first that holds.
public sealed partial class WorkspacePage
{
    private Func<Task>? _loaderNoticeAction;
    private Action? _loaderNoticeClosed;

    private void RefreshLoaderNotice()
    {
        if (LoaderNoticeInfoBar is null) return;
        WorkspaceRepository? repository = _services.Repositories.Selected;
        (_loaderNoticeAction, _loaderNoticeClosed) = (null, null);
        CombinationUserIniTextBox.PlaceholderText = SlotService.StateFileName(repository);
        CaptureCombinationStateCheckBox.Content = T(repository?.IsEff == true ? "Eff.IncludeValues" : "Updates.IncludeD3dxUserIniParametersWhen");
        if (repository is { IsEff: true } && EffService.Inspect(repository) is { State: not EffInstallState.Ready } found)
        {
            Show(InfoBarSeverity.Warning, found.State switch
            {
                EffInstallState.NotInstalled => T("Eff.StateNotInstalled"),
                EffInstallState.ModsLinkBroken => T("Eff.StateLinkBroken"),
                EffInstallState.NoModsFolder => T("Eff.StateNoMods"),
                _ => T("Eff.StateNoGame")
            }, T("Eff.NoticeNotReady"), T("Eff.NoticeSetUp"), () => _services.Eff.SetUpAsync(repository), null);
            return;
        }
        if (repository?.PausedMods is { Count: > 0 } paused)
        {
            string other = repository.IsEff ? "EFMI" : "EFF";
            Show(InfoBarSeverity.Informational, T("Eff.NoticePausedTitle", EffService.LoaderName(repository)), T("Eff.NoticePaused", other, paused.Count),
                T("Eff.NoticeResume", EffService.LoaderName(repository)), () => _services.Eff.ResumeAsync(repository), () => _services.Eff.ForgetPaused(repository));
            return;
        }
        if (repository?.IsEff == true && _services.Eff.Newer is { } newer)
        {
            Show(InfoBarSeverity.Informational, T("Eff.NewVersion", newer), string.Empty, T("Eff.NoticeUpdate"), () => _services.Eff.SetUpAsync(repository), _services.Eff.ForgetNewer);
            return;
        }
        LoaderNoticeInfoBar.IsOpen = false;
        LoaderNoticeInfoBar.Visibility = Visibility.Collapsed;

        void Show(InfoBarSeverity severity, string title, string message, string action, Func<Task> run, Action? closed)
        {
            (LoaderNoticeInfoBar.Severity, LoaderNoticeInfoBar.Title, LoaderNoticeInfoBar.Message) = (severity, title, message);
            LoaderNoticeButton.Content = action;
            LoaderNoticeInfoBar.IsClosable = closed is not null;
            (_loaderNoticeAction, _loaderNoticeClosed) = (run, closed);
            LoaderNoticeInfoBar.Visibility = Visibility.Visible;
            LoaderNoticeInfoBar.IsOpen = true;
        }
    }

    private async void OnLoaderNoticeButtonClick(object sender, RoutedEventArgs e)
    {
        if (_loaderNoticeAction is not { } action) return;
        LoaderNoticeButton.IsEnabled = false;
        try
        {
            await _host.RunUiActionAsync("Loader notice", action);
            await RefreshListsAsync();
        }
        catch (Exception ex) { _host.ReportUiActionFailure("OnLoaderNoticeButtonClick", ex); }
        finally
        {
            LoaderNoticeButton.IsEnabled = true;
            RefreshLoaderNotice();
        }
    }

    private void OnLoaderNoticeClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) _loaderNoticeClosed?.Invoke();
        RefreshLoaderNotice();
    }
}
