using System.Text.Json;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;

namespace ModFolderCopier.WinUI;

// Endfield's Mods come for two loaders and the site does not say for which. The names inside their files do: the cards
// get a tag as each is looked at, after the list is there. Few of a page's Mods are for EFF, so narrowing the list to a
// loader gathers its Mods from all of the site's pages instead (OnlinePage.LoaderZone).
public sealed partial class OnlinePage
{
    internal const int EffOnlyFilter = 3, EfmiOnlyFilter = 4;
    private bool _lookingAtOnlineLoaders;
    private readonly HashSet<int> _onlineLoadersAsked = [];

    private bool ShowsOnlineLoaders => EffService.IsEndfield(_services.Repositories.Selected);

    private void ApplyOnlineLoader(OnlineModTileViewModel model)
    {
        ModLoaderKind? kind = ShowsOnlineLoaders ? _services.OnlineDownloads.Loaders.KindOf(model.Mod.ItemId) : null;
        model.LoaderText = kind switch
        {
            ModLoaderKind.Eff => "EFF", ModLoaderKind.Efmi => "EFMI", ModLoaderKind.Both => "EFF + EFMI", ModLoaderKind.MaybeEff => "EFF?", _ => string.Empty
        };
        model.LoaderToolTip = OnlineLoaderHint(kind);
    }

    private string OnlineLoaderHint(ModLoaderKind? kind) => kind switch
    {
        ModLoaderKind.Eff => T("Eff.TagEff"),
        ModLoaderKind.Efmi => T("Eff.TagEfmi"),
        ModLoaderKind.Both => T("Eff.TagBoth"),
        ModLoaderKind.MaybeEff => T("Eff.TagMaybe"),
        _ => string.Empty
    };

    private bool MatchesOnlineLoaderFilter(OnlineModCard mod, int filter) => _services.OnlineDownloads.Loaders.KindOf(mod.ItemId) switch
    {
        ModLoaderKind.Both => true,
        ModLoaderKind.Eff or ModLoaderKind.MaybeEff => filter == EffOnlyFilter,
        ModLoaderKind.Efmi => filter == EfmiOnlyFilter,
        _ => false
    };

    // Asked for each time the list is shown; a Mod is looked at once, and only while nothing else waits for the site.
    private async void LookAtOnlineLoaders()
    {
        if (_lookingAtOnlineLoaders || !ShowsOnlineLoaders || ShowsOnlineZone || TryGetOnlineRateLimitDelay(out _)) return;
        OnlineModCard[] mods = [.. _services.Online.Page.Mods.Where(mod => mod.ItemId > 0 && !_onlineLoadersAsked.Contains(mod.ItemId))];
        if (mods.Length == 0) return;
        _lookingAtOnlineLoaders = true;
        try
        {
            foreach (OnlineModCard mod in mods) _onlineLoadersAsked.Add(mod.ItemId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await _services.OnlineDownloads.Loaders.LookAsync(_host.Http, [.. mods.Select(mod => (mod.ItemId, mod.Title))],
                _ => DispatcherQueue.TryEnqueue(ShowFoundLoaders), timeout.Token);
        }
        catch (OnlineRateLimitException ex)
        {
            RegisterOnlineRateLimit(ex.RetryAfter);
            foreach (OnlineModCard mod in mods) _onlineLoadersAsked.Remove(mod.ItemId);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
        {
            // The list is there without the tags; the next page, or this one shown again, asks again.
            foreach (OnlineModCard mod in mods.Where(mod => _services.OnlineDownloads.Loaders.KindOf(mod.ItemId) is null)) _onlineLoadersAsked.Remove(mod.ItemId);
            AppLog.LogApplicationIssue("Look at the loaders of online Mods", ex);
            return;
        }
        catch (Exception ex) { AppLog.LogApplicationIssue("Look at the loaders of online Mods", ex); }
        finally { _lookingAtOnlineLoaders = false; }
        if (_services.IsClosing) return;
        ShowFoundLoaders();
        LookAtOnlineLoaders(); // Another page may have come meanwhile.
    }

    private void ShowFoundLoaders()
    {
        if (_services.IsClosing) return;
        RefreshOnlineCardMetrics();
        if (_activeOnlineDetailMod is { } mod) UpdateOnlineConversion(mod);
    }
}
