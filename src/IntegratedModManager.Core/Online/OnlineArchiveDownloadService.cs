using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IntegratedModManager.Core.Online;

/// <param name="Md5">The checksum the website names. A file that came in several pieces is checked against it.</param>
/// <param name="KeepUnfinished">After a failure or a cancellation keep what is there, so that the same download into the same
/// folder goes on with it (<see cref="UnfinishedDownload"/>).</param>
public sealed record OnlineArchiveDownloadRequest(string DownloadUrl, string ProfileUrl,
    string PreferredFileName, string Title, int ItemId, long ExpectedBytes, string? Md5 = null, bool KeepUnfinished = false);
public sealed record OnlineArchiveDownloadProgress(long BytesRead, long TotalBytes)
{
    public double Percent => TotalBytes > 0 ? Math.Clamp(BytesRead * 100d / TotalBytes, 0, 100) : 0;
}
public sealed record OnlineArchiveDownloadResult(string ArchivePath, long BytesRead);
public sealed class OnlineArchiveSizeException(long expected, long actual)
    : IOException($"Downloaded file size is incorrect. Expected approximately {expected} bytes, received {actual} bytes.")
{
    public long ExpectedBytes { get; } = expected;
    public long ActualBytes { get; } = actual;
}

/// <summary>Transport only. Caller owns destination choice, extraction, metadata and UI.
/// The borrowed HttpClient is not disposed. Only the partial file is cleaned up, or kept when the request asks for it.
/// Publication never overwrites an existing destination entry.</summary>
public sealed class OnlineArchiveDownloadService
{
    public static readonly TimeSpan DefaultReadStallTimeout = TimeSpan.FromSeconds(45);

    private readonly HttpClient _client;
    private readonly TimeSpan _readStallTimeout;
    private readonly OnlineArchiveDownloadOptions _options;

    /// <param name="readStallTimeout">How long to wait for data when the server cannot go on where a connection ended.</param>
    public OnlineArchiveDownloadService(HttpClient client, TimeSpan? readStallTimeout = null, OnlineArchiveDownloadOptions? options = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? new();
        _readStallTimeout = readStallTimeout ?? DefaultReadStallTimeout;
        if (_readStallTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(readStallTimeout));
        }
    }

    public async Task<OnlineArchiveDownloadResult> DownloadAsync(OnlineArchiveDownloadRequest download,
        string destinationFolder, Action<OnlineArchiveDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(download);
        if (!Uri.TryCreate(download.DownloadUrl, UriKind.Absolute, out Uri? uri)
            || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("An HTTP(S) download URL is required.", nameof(download));
        string destination = Path.GetFullPath(destinationFolder);
        if (!Directory.Exists(destination)) throw new DirectoryNotFoundException("The download destination no longer exists.");
        cancellationToken.ThrowIfCancellationRequested();
        for (bool again = false; ; again = true)
        {
            // Another task may be at the same download; then this one keeps to itself.
            string partial = UnfinishedDownload.PathFor(destination, download.DownloadUrl);
            SafeFileHandle? file = download.KeepUnfinished ? TryOpen(partial) : null;
            bool keep = file is not null;
            if (file is null)
            {
                partial = Path.Combine(destination, $".imm-{Guid.NewGuid():N}.download");
                file = File.OpenHandle(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous);
            }
            var transfer = new ArchiveTransfer(_client, () => RequestFor(download, uri), file, again ? _options with { Connections = 1 } : _options, _readStallTimeout,
                (done, size) => progress?.Invoke(new(done, download.ExpectedBytes > 0 ? download.ExpectedBytes : size)), keep ? state => state.Save(partial) : null);
            bool remains = false;
            try
            {
                try { await transfer.RunAsync(download.DownloadUrl, keep ? UnfinishedDownload.Read(partial, download.DownloadUrl) : null, cancellationToken).ConfigureAwait(false); }
                catch (ArchiveTransfer.ChangedException) when (!again) { continue; }
                catch
                {
                    remains = keep && UnfinishedDownload.Read(partial, download.DownloadUrl) is { Done: > 0 };
                    throw;
                }
                finally { file.Dispose(); }

                long read = transfer.Done;
                if (download.ExpectedBytes > 0 && Math.Abs(read - download.ExpectedBytes) > 1024)
                    throw new OnlineArchiveSizeException(download.ExpectedBytes, read);
                // Pieces that do not fit: once more in one go. What comes then is what the server has.
                if (transfer.IsPieced && !again && !await IsAsNamedAsync(partial, download.Md5, cancellationToken).ConfigureAwait(false)) continue;
                ValidateResponse(partial, transfer.Headers.MediaType);
                cancellationToken.ThrowIfCancellationRequested();
                string name = OnlineDownloadFilePolicy.ResolveFileName(transfer.Headers.FileName, download.PreferredFileName, transfer.Address, download.Title, download.ItemId);
                string published = OnlineDownloadFilePolicy.MoveWithoutOverwrite(partial, Path.Combine(destination, name));
                return new(published, read);
            }
            finally
            {
                if (!remains)
                {
                    try { File.Delete(partial); }
                    catch { /* Best effort: never delete an existing user's file. */ }
                    UnfinishedDownload.DeleteRecord(partial);
                }
            }
        }
    }

    private static SafeFileHandle? TryOpen(string file)
    {
        try { return File.OpenHandle(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static HttpRequestMessage RequestFor(OnlineArchiveDownloadRequest download, Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Options.Set(OnlineHttpClientFactory.DisableAutomaticDecompressionOption, true);
        request.Headers.Referrer = Uri.TryCreate(download.ProfileUrl, UriKind.Absolute, out Uri? referer)
            && referer.Scheme is "http" or "https" ? referer : new Uri("https://gamebanana.com/");
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        return request;
    }

    private static async Task<bool> IsAsNamedAsync(string file, string? md5, CancellationToken cancellationToken)
    {
        if (md5 is not { Length: 32 }) return true;
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await MD5.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)).Equals(md5, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateResponse(string file, string? mediaType)
    {
        if (!string.IsNullOrEmpty(OnlineDownloadFilePolicy.DetectArchiveExtension(file))) return;
        // A bounded read, not File.ReadAllBytes on a potentially large response.
        using var stream = File.OpenRead(file);
        byte[] bytes = new byte[512];
        int count = stream.Read(bytes);
        if (count == 0) throw new InvalidDataException("The download returned an empty file.");
        string preview = Encoding.UTF8.GetString(bytes, 0, count);
        string type = mediaType?.ToLowerInvariant() ?? string.Empty;
        if (type.Contains("text/") || type.Contains("html") || type.Contains("json")
            || preview.Contains("<html", StringComparison.OrdinalIgnoreCase)
            || preview.Contains("<!doctype", StringComparison.OrdinalIgnoreCase)
            || preview.Contains("too many requests", StringComparison.OrdinalIgnoreCase)
            || preview.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The download returned a web page or text response instead of an archive.");
    }
}

public static class OnlineDownloadFilePolicy
{
    public static string ResolveFileName(string? serverName, string? preferredName, Uri? responseUri, string title, int itemId)
    {
        foreach (string? value in new[] { serverName, preferredName,
            responseUri is not null && Path.HasExtension(responseUri.LocalPath) ? responseUri.LocalPath : null })
        {
            string safe = SafeLeafName(value);
            if (safe.Length > 0) return safe;
        }
        string safeTitle = SafeLeafName(title);
        return SafeLeafName($"{(safeTitle.Length > 0 ? safeTitle : "mod")}-{itemId}.zip");
    }

    private static string SafeLeafName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        // Apply Windows rules even in portable Core tests. Never trust HTTP filenames as paths.
        string leaf = name.Trim().Trim('"').Replace('\\', '/').Split('/').Last().Trim();
        leaf = string.Concat(leaf.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c)).Trim().TrimEnd('.', ' ');
        if (leaf is "" or "." or "..") return string.Empty;
        string stem = leaf.Split('.')[0].TrimEnd(' ', '.');
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && "123456789¹²³".Contains(stem[3])))
            leaf = "_" + leaf;
        if (leaf.Length > 200)
        {
            string extension = Path.GetExtension(leaf);
            leaf = extension.Length <= 20 ? leaf[..(200 - extension.Length)] + extension : leaf[..200];
        }
        return leaf;
    }

    public static string MoveWithoutOverwrite(string source, string desired)
    {
        for (int suffix = 1; suffix <= 10000; suffix++)
        {
            string candidate = suffix == 1 ? desired : Path.Combine(Path.GetDirectoryName(desired)!,
                $"{Path.GetFileNameWithoutExtension(desired)}-{suffix}{Path.GetExtension(desired)}");
            try { File.Move(source, candidate, overwrite: false); return candidate; }
            catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate)) { } // Name taken: try the next suffix.
        }
        throw new IOException("No unused download file name could be reserved.");
    }

    public static string DetectArchiveExtension(string file)
    {
        using var stream = File.OpenRead(file);
        Span<byte> header = stackalloc byte[8];
        int count = stream.Read(header);
        ReadOnlySpan<byte> bytes = header[..count];
        if (count >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] is 0x03 or 0x05 or 0x07 && bytes[3] is 0x04 or 0x06 or 0x08) return ".zip";
        if (bytes.StartsWith(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C })) return ".7z";
        if (bytes.StartsWith(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07 })) return ".rar";
        if (bytes.StartsWith(new byte[] { 0x1F, 0x8B })) return ".gz";
        if (bytes.StartsWith(new byte[] { 0x42, 0x5A, 0x68 })) return ".bz2";
        if (bytes.StartsWith(new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 })) return ".xz";
        if (bytes.StartsWith(new byte[] { 0x28, 0xB5, 0x2F, 0xFD })) return ".zst";
        return string.Empty;
    }
}
