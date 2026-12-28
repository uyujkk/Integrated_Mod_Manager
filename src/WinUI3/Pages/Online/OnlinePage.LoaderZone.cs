using System.Text.Json;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;

namespace ModFolderCopier.WinUI;

// The zone of one loader's Mods. The site cannot list them, so its pages are read one after another and the Mods for the
// loader gathered into pages of their own, as far as the page shown needs. Cards appear as they are found.
public sealed partial class OnlinePage
{
    private static readonly TimeSpan RequestPace = TimeSpan.FromMilliseconds(110);
    private OnlineGathering<OnlineModCard>? _onlineZone;
    private string _onlineZoneSource = string.Empty;
    private int _onlineZonePage = 1;

    private bool ShowsOnlineZone => _services.Online.Page.AuthorWorkFilter >= EffOnlyFilter && ShowsOnlineLoaders;
    private string OnlineZoneLoader => _services.Online.Page.AuthorWorkFilter == EffOnlyFilter ? "EFF" : "EFMI";
    private bool HasPreviousOnlinePage => ShowsOnlineZone ? _onlineZonePage > 1 : _services.Online.Page.HasPreviousPage;
    private bool HasNextOnlinePage => ShowsOnlineZone ? _onlineZone?.HasNext(_onlineZonePage) == true : _services.Online.Page.HasNextPage;

    // The zone's part of the list's key. Another category, character, order or loader is another zone, from its first page.
    private string OnlineZoneKey(string source)
    {
        if (!ShowsOnlineZone) return string.Empty;
        source += "|" + OnlineZoneLoader;
        if (_onlineZone is null || source != _onlineZoneSource)
        {
            _onlineZone = new(OnlineDisplayPageSize, mod => mod.ItemId);
            _onlineZoneSource = source;
            _onlineZonePage = 1;
        }
        return $"|zone={OnlineZoneLoader}|shown={_onlineZonePage}";
    }

    private void OnOnlineEffZoneClicked(object sender, RoutedEventArgs e)
    {
        _services.Online.Page.AuthorWorkFilter = _services.Online.Page.AuthorWorkFilter == EffOnlyFilter ? 0 : EffOnlyFilter;
        ResetOnlineBrowsePosition();
        RefreshOnlinePaneV2();
        _host.SaveShellConfig();
    }

    private void ApplyOnlineEffZoneButton()
    {
        Visibility visible = ShowsOnlineLoaders ? Visibility.Visible : Visibility.Collapsed;
        if (OnlineEffZoneButton.Visibility != visible)
        {
            OnlineEffZoneButton.Visibility = visible;
            // The row's buttons take another width now.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateOnlineToolbarLayout);
        }
        OnlineEffZoneButton.IsChecked = ShowsOnlineZone && _services.Online.Page.AuthorWorkFilter == EffOnlyFilter;
        OnlineEffZoneButton.Content = T("OnlineZone.Eff");
        AutomationProperties.SetName(OnlineEffZoneButton, T("OnlineZone.Eff"));
        SetOnlineHint(OnlineEffZoneButton, T("OnlineZone.EffHint"));
    }

    private async Task LoadOnlineZoneAsync(string configKey, string cacheCategoryKey, Func<int, CancellationToken, Task<OnlineCategoryPageResult>> fetch, bool forceReload)
    {
        OnlineGathering<OnlineModCard> zone = _onlineZone!;
        int shown = _onlineZonePage, filter = _services.Online.Page.AuthorWorkFilter;
        string loader = OnlineZoneLoader;
        var cancellation = new CancellationTokenSource();
        _onlineModListCancellation = cancellation;
        int version = ++_onlineModRequestVersion;
        ++_onlineDownloadEnrichmentVersion;
        bool Current() => version == _onlineModRequestVersion && !cancellation.IsCancellationRequested && !_services.IsClosing
            && ReferenceEquals(zone, _onlineZone) && shown == _onlineZonePage && ShowsOnlineZone;
        int failures = 0;
        void Show()
        {
            _services.Online.Page.Mods.Clear();
            _services.Online.Page.Mods.AddRange(zone.PageOf(shown));
            _lastLoadedOnlineConfigKey = configKey;
            _isLoadingOnlineMods = _services.Online.Page.Mods.Count == 0 && !zone.IsReady(shown);
            SetOnlineStatus(zone.IsComplete ? M("OnlineZone.Done", loader, zone.Found)
                : zone.IsReady(shown) ? M("OnlineZone.More", loader, zone.Found) : M("OnlineZone.Looking", loader));
            SetOnlineCacheStatus(null);
            RefreshOnlinePaneV2();
        }

        try
        {
            _blockedOnlineAutoLoadConfigKey = null;
            HideOnlineLoadError();
            Show();
            while (!zone.IsReady(shown))
            {
                try
                {
                    // Pages turned before come from the cache, and each file was looked at once, so this is quick the next time.
                    OnlineCategoryPageResult? page = forceReload ? null : await TryReadOnlineCategoryPageCacheAsync(cacheCategoryKey, zone.NextSource);
                    if (page is null)
                    {
                        if (TryGetOnlineRateLimitDelay(out TimeSpan left)) throw new OnlineRateLimitException(left);
                        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                        limit.CancelAfter(OnlineModListRequestTimeout);
                        page = await fetch(zone.NextSource, limit.Token);
                        ResetOnlineRateLimit();
                        try { await FillOnlineDownloadCountsAsync(page.Mods, limit.Token); }
                        catch (Exception ex) when (!cancellation.IsCancellationRequested && ex is not OnlineRateLimitException
                            && ex is (HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)) { } // The cards show none then.
                        await WriteOnlineCategoryPageCacheAsync(cacheCategoryKey, page);
                    }
                    if (!Current()) return;
                    MergeOnlineCharacterOptionsFromMods(page.Mods);
                    PopulateOnlineCharacterOptions();
                    OnlineModCard[] listed = [.. InOnlineList(page.Mods)];
                    GameBananaModFiles loaders = _services.OnlineDownloads.Loaders;
                    int asked = loaders.Asked;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token))
                    {
                        limit.CancelAfter(TimeSpan.FromSeconds(60));
                        await loaders.LookAsync(_host.Http, [.. listed.Select(mod => (mod.ItemId, mod.Title))], null, limit.Token,
                            filter == EffOnlyFilter ? GameBananaModFiles.EffStart : null);
                    }
                    if (!Current()) return;
                    zone.Add(OnlineBrowseOrder.Arrange(listed.Where(mod => MatchesOnlineLoaderFilter(mod, filter)), _services.Online.Page.SortMode),
                        page.Mods.Count, page.TotalCount, page.TotalPages);
                    failures = 0;
                    Show();
                    // The site refuses all requests for a while after about 1000 in a minute.
                    TimeSpan pace = (loaders.Asked - asked) * RequestPace - watch.Elapsed;
                    if (!zone.IsReady(shown) && pace > TimeSpan.Zero) await Task.Delay(pace, cancellation.Token);
                    if (!Current()) return;
                }
                // Many requests in a row: one that fails is not the end.
                catch (Exception ex) when (!cancellation.IsCancellationRequested && ex is not OnlineRateLimitException
                    && ex is (HttpRequestException or OperationCanceledException or JsonException or InvalidDataException) && ++failures < 3)
                {
                    await Task.Delay(1000 * failures, cancellation.Token);
                    if (!Current()) return;
                }
                catch (OnlineRateLimitException ex)
                {
                    TimeSpan pause = TryGetOnlineRateLimitDelay(out TimeSpan left) ? left : RegisterOnlineRateLimit(ex.RetryAfter);
                    if (!Current()) return;
                    SetOnlineStatus(M("OnlineZone.Waiting", Math.Max(1, (int)Math.Ceiling(pause.TotalSeconds))));
                    await Task.Delay(pause + TimeSpan.FromMilliseconds(200), cancellation.Token);
                    if (!Current()) return;
                    SetOnlineStatus(M("OnlineZone.Looking", loader));
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or IOException)
        {
            _host.LogApplicationIssue("Gather one loader's Mods", ex);
            if (!Current()) return;
            _blockedOnlineAutoLoadConfigKey = configKey;
            SetOnlineStatus(M("OnlineZone.Stopped"));
            ShowOnlineLoadError(T("OnlineZone.Stopped"));
        }
        finally
        {
            if (version == _onlineModRequestVersion)
            {
                _isLoadingOnlineMods = false;
                if (ReferenceEquals(_onlineModListCancellation, cancellation)) _onlineModListCancellation = null;
                RefreshOnlineButtonTextBlock.Text = T("Settings.RefreshOnlineList");
                RefreshOnlinePaneV2();
            }
            cancellation.Dispose();
        }
    }
}
