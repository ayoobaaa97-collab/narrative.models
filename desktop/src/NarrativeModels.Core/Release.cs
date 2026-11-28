using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NarrativeModels.Core;

public sealed record ReleaseFile(string Path, long DecodedBytes, string DecodedSha256);

public sealed class ReleaseInventory
{
    public required int SchemaVersion { get; init; }
    public required string Revision { get; init; }
    public required IReadOnlyList<ReleaseFile> Files { get; init; }
    public required byte[] RawBytes { get; init; }

    static readonly Regex AllowedPath = new(@"^(catalog|channels|resources|fab-resources)\.json$|^shared-library/(manifest\.json|(index|details)-\d{3}\.json\.gz)$");
    static readonly Regex Sha = new("^[0-9a-f]{64}$");
    public const long MaxDecodedFileBytes = 256L * 1024 * 1024;

    public static ReleaseInventory Parse(byte[] bytes)
    {
        var n = JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException("desktop-release.json is not a JSON object.");
        var schema = n["schemaVersion"]?.GetValue<int>() ?? 0;
        if (schema != 1) throw new UnsupportedSchemaException($"Release schema {schema} is not supported by this version of narrative.models. Install the latest staff app.");
        var revision = n["revision"]?.GetValue<string>() ?? "";
        if (!Sha.IsMatch(revision)) throw new InvalidDataException("Release revision is not a SHA-256 value.");
        var files = new List<ReleaseFile>();
        foreach (var f in n["files"] as JsonArray ?? [])
        {
            var path = f?["path"]?.GetValue<string>() ?? "";
            var size = f?["decodedBytes"]?.GetValue<long>() ?? -1;
            var sha = f?["decodedSha256"]?.GetValue<string>() ?? "";
            if (!IsSafePath(path)) throw new InvalidDataException("Rejected release path: " + path);
            if (size < 0 || size > MaxDecodedFileBytes) throw new InvalidDataException("Release file size out of range: " + path);
            if (!Sha.IsMatch(sha)) throw new InvalidDataException("Release file hash invalid: " + path);
            files.Add(new ReleaseFile(path, size, sha));
        }
        if (files.Select(f => f.Path).Distinct().Count() != files.Count) throw new InvalidDataException("Duplicate path in release.");
        foreach (var required in new[] { "catalog.json", "shared-library/manifest.json" })
            if (!files.Any(f => f.Path == required)) throw new InvalidDataException("Release lacks " + required);
        // The revision is the SHA-256 of the compact file list, as scripts/build-desktop-release.cjs writes it.
        var compact = JsonSerializer.Serialize(files.Select(f => new { path = f.Path, decodedBytes = f.DecodedBytes, decodedSha256 = f.DecodedSha256 }));
        if (Hex(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(compact))) != revision)
            throw new InvalidDataException("Release revision does not match its file list.");
        return new ReleaseInventory { SchemaVersion = schema, Revision = revision, Files = files, RawBytes = bytes };
    }

    public static bool IsSafePath(string path) =>
        AllowedPath.IsMatch(path) && !path.Contains("..") && !path.Contains('\\') && !System.IO.Path.IsPathRooted(path);

    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    /// <summary>Decode actual gzip bytes (magic 1F 8B) with a size limit; otherwise return the bytes unchanged.</summary>
    public static byte[] Decode(byte[] bytes, long limit = MaxDecodedFileBytes)
    {
        if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return bytes;
        using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = gz.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("Decoded file exceeds the size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    public static void Verify(ReleaseFile file, byte[] decoded)
    {
        if (decoded.LongLength != file.DecodedBytes) throw new InvalidDataException($"{file.Path}: expected {file.DecodedBytes} bytes, received {decoded.LongLength}.");
        if (Hex(SHA256.HashData(decoded)) != file.DecodedSha256) throw new InvalidDataException($"{file.Path}: SHA-256 mismatch.");
    }
}

/// <summary>Where a release comes from: the published site, or a folder (an exported snapshot from another PC).</summary>
public interface IReleaseSource
{
    string Description { get; }
    Task<byte[]> GetInventoryAsync(CancellationToken ct);
    Task<byte[]> GetFileAsync(string path, long expectedDecodedBytes, CancellationToken ct);
}

public sealed class HttpReleaseSource : IReleaseSource, IDisposable
{
    readonly HttpClient http;
    readonly Uri inventoryUri;
    public string Description => inventoryUri.AbsoluteUri;
    public TimeSpan FileTimeout { get; init; } = TimeSpan.FromSeconds(90);
    public int Retries { get; init; } = 3;

    public HttpReleaseSource(Uri inventoryUri, HttpMessageHandler? handler = null)
    {
        if (!(inventoryUri.Scheme == Uri.UriSchemeHttps || (inventoryUri.Scheme == Uri.UriSchemeHttp && inventoryUri.IsLoopback)))
            throw new ArgumentException("Releases must be read over HTTPS (or HTTP on this computer for testing).");
        this.inventoryUri = inventoryUri;
        // Redirects are rejected: a release must be served from the configured origin.
        http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("narrative.models-staff/1.0");
    }

    public Task<byte[]> GetInventoryAsync(CancellationToken ct) => FetchAsync(inventoryUri, 4 * 1024 * 1024, ct);

    public Task<byte[]> GetFileAsync(string path, long expectedDecodedBytes, CancellationToken ct)
    {
        if (!ReleaseInventory.IsSafePath(path)) throw new InvalidDataException("Rejected release path: " + path);
        var uri = new Uri(inventoryUri, path);
        if (uri.Scheme != inventoryUri.Scheme || uri.Authority != inventoryUri.Authority) throw new InvalidDataException("Cross-origin release path rejected.");
        return FetchAsync(uri, Math.Min(ReleaseInventory.MaxDecodedFileBytes, expectedDecodedBytes + 1024 * 1024), ct);
    }

    async Task<byte[]> FetchAsync(Uri uri, long limit, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(FileTimeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if ((int)response.StatusCode is >= 300 and < 400) throw new InvalidDataException($"Unexpected redirect from {uri}.");
                if (response.StatusCode == HttpStatusCode.NotFound) throw new FileNotFoundException("Release file missing on the server: " + uri);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Response exceeds the size limit: " + uri);
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var ms = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    if (ms.Length + read > limit) throw new InvalidDataException("Response exceeds the size limit: " + uri);
                    ms.Write(buffer, 0, read);
                }
                return ms.ToArray();
            }
            catch (Exception e) when (attempt < Retries && !ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or IOException && e is not FileNotFoundException)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
    }

    public void Dispose() => http.Dispose();
}

public sealed class FolderReleaseSource(string folder) : IReleaseSource
{
    public string Description => folder;
    public Task<byte[]> GetInventoryAsync(CancellationToken ct) => File.ReadAllBytesAsync(Path.Combine(folder, "desktop-release.json"), ct);
    public Task<byte[]> GetFileAsync(string path, long expectedDecodedBytes, CancellationToken ct)
    {
        if (!ReleaseInventory.IsSafePath(path)) throw new InvalidDataException("Rejected release path: " + path);
        var full = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Path traversal rejected.");
        return File.ReadAllBytesAsync(full, ct);
    }
}

public sealed record SyncProgress(string Stage, int Done, int Total, string Detail = "");

public sealed record SyncResult(bool Changed, string Revision, int DownloadedFiles, int ReusedFiles, CatalogueStats Stats, TimeSpan Elapsed);
