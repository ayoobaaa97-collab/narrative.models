using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NarrativeModels.Core;

namespace NarrativeModels.Tests;

/// <summary>Locates the published release in the repository's dist/ folder and builds small real-data fixtures from it.</summary>
public static class Fixtures
{
    public static string Dist
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("NARRATIVE_DIST");
            if (env != null) return env;
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "dist", "desktop-release.json"))) return Path.Combine(d.FullName, "dist");
            throw new DirectoryNotFoundException("dist/desktop-release.json not found; set NARRATIVE_DIST.");
        }
    }

    public static string TempDir(string name)
    {
        var d = Path.Combine(Path.GetTempPath(), "nm-tests", name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    public static byte[] Gz(byte[] b) { using var ms = new MemoryStream(); using (var g = new GZipStream(ms, CompressionLevel.Fastest, true)) g.Write(b); return ms.ToArray(); }
    public static JsonNode ReadDist(string rel) => JsonNode.Parse(ReleaseInventory.Decode(File.ReadAllBytes(Path.Combine(Dist, rel))))!;

    /// <summary>
    /// A miniature release built from real records: selected base records (including the RevitOne TAISHA fixtures and an
    /// identity conflict) and real shared rows with their real detail entries. Writes desktop-release.json like
    /// scripts/build-desktop-release.cjs.
    /// </summary>
    public static string MiniRelease(string folder, int sharedRows = 40, Action<JsonObject>? editCatalog = null)
    {
        Directory.CreateDirectory(Path.Combine(folder, "shared-library"));
        var catalog = (JsonObject)ReadDist("catalog.json");
        var models = (JsonArray)catalog["models"]!;
        var pick = models.OfType<JsonObject>().Where((m, i) => i < 6 || m["id"]!.ToString() == "web-revitone-2871" || m["identityConflict"]?.GetValue<bool>() == true)
            .Take(14).Select(m => m.DeepClone()).ToArray();
        catalog["models"] = new JsonArray(pick);
        editCatalog?.Invoke(catalog);
        File.WriteAllText(Path.Combine(folder, "catalog.json"), catalog.ToJsonString());
        foreach (var doc in new[] { "channels.json", "resources.json", "fab-resources.json" }) File.Copy(Path.Combine(Dist, doc), Path.Combine(folder, doc));

        var manifest = (JsonObject)ReadDist("shared-library/manifest.json");
        var all = (JsonArray)ReadDist("shared-library/index-021.json.gz");
        var rows = all.Take(sharedRows).Concat(all.Where(r => r![0]!.GetValue<string>() == "1375941084:715")).DistinctBy(r => r![0]!.GetValue<string>()).Select(r => r!.DeepClone()).ToArray();
        var shards = rows.Select(r => r![11]!.GetValue<int>()).Distinct().ToList();
        var keys = rows.Select(r => r![0]!.GetValue<string>()).ToHashSet();
        File.WriteAllBytes(Path.Combine(folder, "shared-library", "index-000.json.gz"), Gz(Encoding.UTF8.GetBytes(new JsonArray(rows).ToJsonString())));
        foreach (var s in shards)
        {
            var name = $"details-{s:000}.json.gz";
            var detail = ((JsonArray)ReadDist("shared-library/" + name)).OfType<JsonObject>().Where(d => keys.Contains(d["id"]!.GetValue<string>())).Select(d => d.DeepClone()).ToArray();
            File.WriteAllBytes(Path.Combine(folder, "shared-library", name), Gz(Encoding.UTF8.GetBytes(new JsonArray(detail).ToJsonString())));
        }
        manifest["indexFiles"] = new JsonArray("index-000.json.gz");
        manifest["detailFiles"] = new JsonArray(shards.Select(s => (JsonNode)$"details-{s:000}.json.gz").ToArray());
        manifest["importedRecords"] = rows.Length;
        manifest["totalCatalogueRecords"] = rows.Length + pick.Length;
        File.WriteAllText(Path.Combine(folder, "shared-library", "manifest.json"), manifest.ToJsonString());
        WriteInventory(folder);
        return folder;
    }

    public static void WriteInventory(string folder)
    {
        var files = new List<string> { "catalog.json", "channels.json", "resources.json", "fab-resources.json", "shared-library/manifest.json" };
        var manifest = (JsonObject)JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder, "shared-library", "manifest.json")))!;
        files.AddRange(((JsonArray)manifest["indexFiles"]!).Concat((JsonArray)manifest["detailFiles"]!).Select(f => "shared-library/" + f!.GetValue<string>()));
        var entries = files.Select(f =>
        {
            var decoded = ReleaseInventory.Decode(File.ReadAllBytes(Path.Combine(folder, f.Replace('/', Path.DirectorySeparatorChar))));
            return new { path = f, decodedBytes = (long)decoded.Length, decodedSha256 = Convert.ToHexString(SHA256.HashData(decoded)).ToLowerInvariant() };
        }).ToList();
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entries)))).ToLowerInvariant();
        File.WriteAllText(Path.Combine(folder, "desktop-release.json"), JsonSerializer.Serialize(new { schemaVersion = 1, revision, files = entries }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }
}

/// <summary>A release source whose inventory changes after the first read, to simulate a publish during download.</summary>
public sealed class ChangingSource(string folder, string otherFolder) : IReleaseSource
{
    int reads;
    public string Description => folder;
    public Task<byte[]> GetInventoryAsync(CancellationToken ct) => File.ReadAllBytesAsync(Path.Combine(reads++ == 0 ? folder : otherFolder, "desktop-release.json"), ct);
    public Task<byte[]> GetFileAsync(string path, long n, CancellationToken ct) => new FolderReleaseSource(folder).GetFileAsync(path, n, ct);
}
