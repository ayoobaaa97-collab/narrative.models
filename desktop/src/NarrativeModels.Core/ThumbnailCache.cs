using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace NarrativeModels.Core;

public enum PreviewState { Cached, Unavailable, Blocked, Offline }

/// <summary>
/// Lazy preview fetch with an HTTPS host allowlist, timeouts, a per-file size cap and a bounded on-disk cache.
/// Captions and filenames are never used to build URLs; only validated preview references are fetched.
/// </summary>
public sealed class ThumbnailCache : IDisposable
{
    static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase) { "i7amood1997-arch.github.io", "media.fab.com" };
    const long MaxFileBytes = 15 * 1024 * 1024;
    readonly string folder;
    readonly HttpClient http;
    readonly ConcurrentDictionary<string, Task<string?>> inflight = new();
    readonly SemaphoreSlim gate = new(6);
    public Uri SiteBase { get; set; }
    public bool Enabled { get; set; } = true;
    public long LimitBytes { get; set; } = 1024L * 1024 * 1024;

    public ThumbnailCache(string folder, Uri siteBase, HttpMessageHandler? handler = null)
    {
        this.folder = folder;
        SiteBase = siteBase;
        Directory.CreateDirectory(folder);
        http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("narrative.models-staff/1.0");
    }

    public Uri? Resolve(string reference)
    {
        var safe = Text.SafeImage(reference);
        if (safe.Length == 0)
            return Uri.TryCreate(reference, UriKind.Absolute, out var fab) && fab.Scheme == Uri.UriSchemeHttps && fab.Host == "media.fab.com" ? fab : null;
        var uri = safe.StartsWith("images/") ? new Uri(SiteBase, safe) : new Uri(safe);
        var siteOk = uri.Host.Equals(SiteBase.Host, StringComparison.OrdinalIgnoreCase) && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback);
        return siteOk || (uri.Scheme == Uri.UriSchemeHttps && AllowedHosts.Contains(uri.Host)) ? uri : null;
    }

    /// <summary>Cache key: site-relative previews (images/…) are keyed by their reference so a changed release host keeps the cache valid offline.</summary>
    string PathFor(string reference, Uri uri)
    {
        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (ext is not (".webp" or ".jpg" or ".jpeg" or ".png" or ".avif")) ext = ".img";
        var key = reference.StartsWith("images/") ? "site:" + reference : uri.AbsoluteUri;
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32].ToLowerInvariant() + ext);
    }

    public string? CachedPath(string reference)
    {
        var uri = Resolve(reference);
        if (uri == null) return null;
        var p = PathFor(reference, uri);
        return File.Exists(p) ? p : null;
    }

    /// <summary>Returns a local file path for the preview, or null with the reason.</summary>
    public async Task<(string? Path, PreviewState State)> GetAsync(string reference, CancellationToken ct)
    {
        var uri = Resolve(reference);
        if (uri == null) return (null, PreviewState.Blocked);
        var path = PathFor(reference, uri);
        if (File.Exists(path)) { try { File.SetLastAccessTimeUtc(path, DateTime.UtcNow); } catch { } return (path, PreviewState.Cached); }
        if (!Enabled) return (null, PreviewState.Offline);
        var task = inflight.GetOrAdd(path, _ => Download(uri, path));
        try
        {
            var result = await task.WaitAsync(ct);
            return (result, result == null ? PreviewState.Unavailable : PreviewState.Cached);
        }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException) { return (null, PreviewState.Offline); }
        catch { return (null, PreviewState.Unavailable); }
    }

    async Task<string?> Download(Uri uri, string path)
    {
        await gate.WaitAsync();
        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            if (response.Content.Headers.ContentType?.MediaType is { } mt && !mt.StartsWith("image/")) return null;
            if (response.Content.Headers.ContentLength > MaxFileBytes) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (bytes.Length == 0 || bytes.Length > MaxFileBytes) return null;
            var tmp = path + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes);
            File.Move(tmp, path, true);
            return path;
        }
        finally { gate.Release(); inflight.TryRemove(path, out _); }
    }

    /// <summary>Delete least-recently-used previews above the limit.</summary>
    public (int Files, long Bytes) Prune()
    {
        var files = new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.LastAccessTimeUtc).ToList();
        long total = 0; int removed = 0;
        foreach (var f in files)
        {
            total += f.Length;
            if (total > LimitBytes || f.Name.EndsWith(".tmp")) { try { f.Delete(); removed++; } catch { } }
        }
        return (removed, Math.Min(total, LimitBytes));
    }

    public long SizeBytes() => new DirectoryInfo(folder).GetFiles().Sum(f => f.Length);

    public void Dispose() { http.Dispose(); gate.Dispose(); }
}
