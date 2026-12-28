using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Online preview images: downloaded once into the app's image cache (cache\online-images), decoded from there, and
/// trimmed by size (moved from the Online page in stage J6). The window attaches the HTTP client at startup.
/// </summary>
internal sealed class ImageService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    public const long MaxImageBytes = 20L * 1024 * 1024;
    private const int MaxConcurrentRemoteDownloads = 6;
    private const long MaxMemoryCacheBytes = 96L * 1024 * 1024;
    private readonly string _cachePath = Path.Combine(AppContext.BaseDirectory, "cache", "online-images");
    private readonly OnlineImageMemoryCache<BitmapImage> _memoryCache = new(capacity: 240, maxBytes: MaxMemoryCacheBytes);
    private readonly ConcurrentDictionary<string, byte> _touchedThisSession = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _remoteDownloadGate = new(MaxConcurrentRemoteDownloads, MaxConcurrentRemoteDownloads);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _priorityPromotions = new(StringComparer.Ordinal);
    private volatile bool _cacheDirectoryEnsured;
    private Action<string, Exception> _log = (_, _) => { };

    private HttpClient Http { get; set; } = null!;

    /// <summary>Called once the window has its HTTP client and log.</summary>
    public void Attach(HttpClient http, Action<string, Exception> log)
    {
        Http = http;
        _log = log;
    }

    private static string MemoryCacheKey(string url, int decodePixelWidth)
        => $"{decodePixelWidth}|{url}";

    /// <summary>Returns a bounded thumbnail bitmap already warm in memory, or null without touching disk.</summary>
    public BitmapImage? TryGetMemoryCachedBitmap(string? imageUrl, int decodePixelWidth = 0)
        => decodePixelWidth > 0
            && !string.IsNullOrWhiteSpace(imageUrl)
            && _memoryCache.TryGet(MemoryCacheKey(imageUrl, decodePixelWidth), out BitmapImage? cached)
            ? cached
            : null;

    /// <summary>Shows a cached online image in <paramref name="image"/>.</summary>
    public async Task LoadCachedAsync(Image image, string url, CancellationToken cancellationToken = default)
    {
        if (TryGetMemoryCachedBitmap(url, decodePixelWidth: 640) is { } cached)
        {
            if (!cancellationToken.IsCancellationRequested) image.Source = cached;
            return;
        }

        try
        {
            BitmapImage? bitmap = await LoadOnlineBitmapAsync(url, cancellationToken, decodePixelWidth: 640);
            if (bitmap is not null && !cancellationToken.IsCancellationRequested) image.Source = bitmap;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The view was unloaded or switched to another Mod before the image loaded.
        }
    }

    private readonly OnlineImageLoadCoordinator _loads = new();

    public async Task<BitmapImage?> LoadOnlineBitmapAsync(
        string imageUrl, CancellationToken cancellationToken = default, int decodePixelWidth = 0, bool highPriority = false)
    {
        if (TryGetMemoryCachedBitmap(imageUrl, decodePixelWidth) is { } cached)
        {
            return cached;
        }

        TaskCompletionSource? createdPromotion = null;
        if (highPriority)
        {
            if (_priorityPromotions.TryGetValue(imageUrl, out TaskCompletionSource? existing))
            {
                existing.TrySetResult();
            }
            else
            {
                var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                pending.TrySetResult();
                if (_priorityPromotions.TryAdd(imageUrl, pending))
                {
                    createdPromotion = pending;
                }
                else if (_priorityPromotions.TryGetValue(imageUrl, out TaskCompletionSource? raced))
                {
                    raced.TrySetResult();
                }
            }
        }

        string cacheKey = MemoryCacheKey(imageUrl, decodePixelWidth);
        try
        {
            return await _loads.RunAsync(imageUrl, async () =>
            {
                if (TryGetMemoryCachedBitmap(imageUrl, decodePixelWidth) is { } warm)
                {
                    return warm;
                }

                BitmapImage? bitmap = await OnlineImageLoadAdapter.LoadAsync(imageUrl,
                    (url, refresh, token) => GetCachedUriAsync(url, token, refresh, highPriority),
                    async (source, token) =>
                    {
                        token.ThrowIfCancellationRequested();
                        // .NET streams handle long/non-ASCII cache paths. SetSourceAsync
                        // reports decoding errors before the UI declares load success.
                        BitmapImage decoded = await LoadLocalBitmapAsync(source.LocalPath, decodePixelWidth);
                        token.ThrowIfCancellationRequested();
                        return decoded;
                    },
                    exception => _log("Online image decode", exception), cancellationToken);
                if (bitmap is not null && decodePixelWidth > 0)
                {
                    _memoryCache.Set(cacheKey, bitmap, EstimateDecodedBytes(bitmap, decodePixelWidth));
                }
                return bitmap;
            }, cancellationToken);
        }
        finally
        {
            if (createdPromotion is not null)
            {
                _priorityPromotions.TryRemove(new KeyValuePair<string, TaskCompletionSource>(imageUrl, createdPromotion));
            }
        }
    }

    private static long EstimateDecodedBytes(BitmapImage bitmap, int decodePixelWidth)
    {
        long width = bitmap.PixelWidth > 0 ? bitmap.PixelWidth : Math.Max(1, decodePixelWidth);
        long height = bitmap.PixelHeight > 0 ? bitmap.PixelHeight : width;
        return width * height * 4L;
    }

    /// <summary>Tells a picture file from another and from an older version of itself.</summary>
    public static string StampOf(string path)
    {
        var file = new FileInfo(path);
        return $"{path}|{file.LastWriteTimeUtc.Ticks}|{file.Length}";
    }

    public static async Task<BitmapImage> LoadLocalBitmapAsync(string path, int decodePixelWidth = 0)
    {
        using var file = ImageFileReadPolicy.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var bitmap = new BitmapImage();
        if (decodePixelWidth > 0) bitmap.DecodePixelWidth = decodePixelWidth;
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    public Uri? TryGetExistingCachedUri(string imageUrl)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? remoteUri)
            || (remoteUri.Scheme != Uri.UriSchemeHttp && remoteUri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        try
        {
            string cachePath = GetOnlineImageCacheFilePath(remoteUri, imageUrl);
            if (!File.Exists(cachePath))
            {
                return null;
            }

            File.SetLastAccessTimeUtc(cachePath, DateTime.UtcNow);
            return new Uri(cachePath);
        }
        catch
        {
            return null;
        }
    }

    private string GetOnlineImageCacheFilePath(Uri remoteUri, string imageUrl)
    {
        string extension = Path.GetExtension(remoteUri.AbsolutePath).ToLowerInvariant();
        if (!MainWindow.ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            extension = ".jpg";
        }

        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(imageUrl)));
        return Path.Combine(_cachePath, hash + extension);
    }

    public async Task<Uri?> GetCachedUriAsync(
        string imageUrl,
        CancellationToken cancellationToken = default,
        bool forceRefresh = false,
        bool highPriority = false)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? remoteUri)
            || (remoteUri.Scheme != Uri.UriSchemeHttp && remoteUri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        try
        {
            string cachePath = GetOnlineImageCacheFilePath(remoteUri, imageUrl);
            bool needsDownload = forceRefresh || await Task.Run(() =>
            {
                if (!_cacheDirectoryEnsured)
                {
                    Directory.CreateDirectory(_cachePath);
                    _cacheDirectoryEnsured = true;
                }

                if (!File.Exists(cachePath)) return true;
                long length = new FileInfo(cachePath).Length;
                return length is <= 0 or > 26214400;
            }, cancellationToken);

            if (needsDownload)
            {
                byte[]? bytes = await DownloadImageBytesWithRetryAsync(remoteUri, cancellationToken, highPriority);
                if (bytes is null)
                {
                    return null;
                }

                if (bytes.Length == 0 || bytes.Length > 25 * 1024 * 1024)
                {
                    return null;
                }

                if (!_cacheDirectoryEnsured)
                {
                    await Task.Run(() =>
                    {
                        Directory.CreateDirectory(_cachePath);
                        _cacheDirectoryEnsured = true;
                    }, cancellationToken);
                }

                string temporaryPath = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                bool moved = false;
                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    await Task.Run(() => File.Move(temporaryPath, cachePath, true), CancellationToken.None);
                    moved = true;
                }
                finally
                {
                    if (!moved)
                    {
                        string pathToDelete = temporaryPath;
                        _ = Task.Run(() =>
                        {
                            try
                            {
                                if (File.Exists(pathToDelete))
                                {
                                    File.Delete(pathToDelete);
                                }
                            }
                            catch
                            {
                                // Best-effort cleanup of abandoned temporary files.
                            }
                        });
                    }
                }
            }

            TouchCacheAccessOnceAsync(cachePath);
            return new Uri(cachePath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            UiCrashDiagnostics.Write("Image cache failure", exception.ToString());
            _log("Online image cache", exception);
            return null;
        }
    }

    private void TouchCacheAccessOnceAsync(string cachePath)
    {
        if (!_touchedThisSession.TryAdd(cachePath, 0))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                File.SetLastAccessTimeUtc(cachePath, DateTime.UtcNow);
            }
            catch
            {
                // Best-effort LRU timestamp update; never fail or block image display.
            }
        });
    }

    public async Task<byte[]?> DownloadImageBytesWithRetryAsync(
        Uri remoteUri,
        CancellationToken cancellationToken,
        bool highPriority = false)
    {
        string urlKey = remoteUri.OriginalString;
        bool acquiredGate = false;
        bool isPromoted = highPriority;
        if (!isPromoted && _priorityPromotions.TryGetValue(urlKey, out TaskCompletionSource? existingPromotion)
            && existingPromotion.Task.IsCompleted)
        {
            isPromoted = true;
            _priorityPromotions.TryRemove(new KeyValuePair<string, TaskCompletionSource>(urlKey, existingPromotion));
        }

        if (isPromoted)
        {
            _priorityPromotions.TryRemove(urlKey, out _);
        }
        else
        {
            TaskCompletionSource promotion = _priorityPromotions.GetOrAdd(
                urlKey,
                _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            if (promotion.Task.IsCompleted)
            {
                _priorityPromotions.TryRemove(new KeyValuePair<string, TaskCompletionSource>(urlKey, promotion));
            }
            else
            {
                using var gateWaitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _ = promotion.Task.ContinueWith(_ =>
                {
                    try { gateWaitCts.Cancel(); }
                    catch (ObjectDisposedException) { }
                }, TaskScheduler.Default);

                try
                {
                    await _remoteDownloadGate.WaitAsync(gateWaitCts.Token);
                    acquiredGate = true;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && promotion.Task.IsCompleted)
                {
                    // Promoted by a foreground preview request for the same URL.
                }
                finally
                {
                    _priorityPromotions.TryRemove(new KeyValuePair<string, TaskCompletionSource>(urlKey, promotion));
                }
            }
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            OnlineImageDownload download = await OnlineImageDownloader.DownloadAsync(Http, remoteUri, timeout.Token);
            if (download.FailedStatus is { } status)
            {
                _log("Online image download",
                    new HttpRequestException($"Image server returned HTTP {(int)status}.", null, status));
            }
            return download.Bytes;
        }
        finally
        {
            if (acquiredGate)
            {
                _remoteDownloadGate.Release();
            }
        }
    }

    public void TrimCache()
    {
        try
        {
            if (!Directory.Exists(_cachePath))
            {
                return;
            }

            DateTime staleTempCutoff = DateTime.UtcNow - TimeSpan.FromMinutes(10);
            var files = new List<FileInfo>();
            foreach (FileInfo file in new DirectoryInfo(_cachePath).EnumerateFiles())
            {
                if (file.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    if (file.LastWriteTimeUtc < staleTempCutoff)
                    {
                        try
                        {
                            file.Delete();
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Skip temp files still owned by an active download.
                        }
                    }

                    continue;
                }

                files.Add(file);
            }

            files.Sort(static (left, right) => left.LastAccessTimeUtc.CompareTo(right.LastAccessTimeUtc));
            long totalBytes = files.Sum(file => file.Length);
            const long trimThreshold = 250L * 1024 * 1024;
            const long targetSize = 200L * 1024 * 1024;
            if (totalBytes <= trimThreshold)
            {
                return;
            }

            foreach (FileInfo file in files)
            {
                try
                {
                    long length = file.Length;
                    file.Delete();
                    totalBytes -= length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip files actively read by the UI and continue trimming older entries.
                }

                if (totalBytes <= targetSize)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _log("Trim online image cache", ex);
        }
    }
}
