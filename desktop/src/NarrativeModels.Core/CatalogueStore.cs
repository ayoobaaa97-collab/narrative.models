using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace NarrativeModels.Core;

public sealed class MixedReleaseException(string message) : Exception(message);

public sealed record GenerationPointer(string Revision, string Folder, DateTimeOffset ActivatedAt);

public sealed record CatalogueQuery
{
    public string Text { get; init; } = "";
    public string Section { get; init; } = "all";
    public string Category { get; init; } = "";
    /// <summary>Category tree filter: "g:Group" or "s:Group › Sub".</summary>
    public string Tree { get; init; } = "";
    public string ChannelKey { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Renderer { get; init; } = "";
    public string Room { get; init; } = "";
    public string Review { get; init; } = "";
    public string Availability { get; init; } = "";
    public string Sort { get; init; } = "newest";
    public IReadOnlyCollection<string>? OnlyKeys { get; init; }
    public bool HasFilters => Text.Trim().Length > 0 || Tree.Length > 0 || Category.Length > 0 || ChannelKey.Length > 0 || Tag.Length > 0 || Renderer.Length > 0 || Room.Length > 0 || Review.Length > 0 || Availability.Length > 0;
}

public sealed record AssetCard(string Key, string Name, string Type, string Section, string Category, string Subcategory, string Image,
    string Channel, int SourceCount, string ActionUrl, string ActionLabel, string Review, bool Conflict, string TagsLine, string TreeGroup = "", string TreeSub = "")
{
    public string CardCategory => TreeSub.Length > 0 && TreeGroup != "Unclassified" ? TreeSub : Type == "model" ? Category : Taxonomy.TypeLabel(Type);
    public string TreePath => TreeGroup.Length > 0 ? TreeGroup + " › " + TreeSub : TagsLine;
    public string SourceLine => SourceCount > 1 ? $"{Channel} · {SourceCount} posts" : Channel;
    public string ReviewBadge => Conflict ? "Identity review" : Review == "needs_review" ? "To review" : "";
}

public sealed record Facet(string Value, string Label, int Count);

/// <summary>
/// Owns the versioned local catalogue: verified download into staging, import, validation and atomic activation,
/// with the previous generation retained for recovery. Queries always read the active generation.
/// </summary>
public sealed class CatalogueStore
{
    readonly AppPaths paths;
    string? dbPath;
    public GenerationPointer? Active { get; private set; }
    public CatalogueStats? Stats { get; private set; }
    public string SharedOrigin { get; private set; } = "";
    public string? RecoveryNote { get; private set; }
    /// <summary>During a first-time import: the staging database with the committed base catalogue, browseable read-only.</summary>
    public string? PreviewDb { get; private set; }
    public bool IsPreview => dbPath == null && PreviewDb != null;
    /// <summary>A generation whose verified files are present but whose database predates this app version (rebuild offline).</summary>
    public string? LocalRebuildSource { get; private set; }

    public CatalogueStore(AppPaths paths) => this.paths = paths;

    string CurrentFile => Path.Combine(paths.Catalogue, "current.json");
    string PreviousFile => Path.Combine(paths.Catalogue, "previous.json");

    /// <summary>Open the last complete generation. Interrupted staging folders are discarded.</summary>
    public bool Open()
    {
        foreach (var d in Directory.GetDirectories(paths.Catalogue, "staging-*"))
            try { Directory.Delete(d, true); paths.Log("Discarded interrupted staging " + d); } catch { }
        foreach (var (file, label) in new[] { (CurrentFile, "current"), (PreviousFile, "previous") })
        {
            var p = ReadPointer(file);
            if (p == null) continue;
            try
            {
                var db = Path.Combine(paths.Catalogue, p.Folder, "catalogue.db");
                using var c = Connect(db);
                Stats = CatalogueImporter.Validate(c);
                SharedOrigin = Meta(c, "sharedOrigin");
                if (Meta(c, "revision") != p.Revision) throw new InvalidDataException("Generation revision mismatch.");
                dbPath = db; Active = p;
                if (label == "previous") { RecoveryNote = "The newest local catalogue was damaged; the previous complete release was restored."; WritePointer(CurrentFile, p); }
                return true;
            }
            catch (OutdatedCatalogueException e)
            {
                var folder = Path.Combine(paths.Catalogue, p.Folder);
                if (LocalRebuildSource == null && File.Exists(Path.Combine(folder, "desktop-release.json"))) LocalRebuildSource = folder;
                paths.Log($"Generation {label} needs a rebuild: {e.Message}");
            }
            catch (Exception e) { paths.Log($"Generation {label} unusable: {e.Message}"); }
        }
        return false;
    }

    static GenerationPointer? ReadPointer(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<GenerationPointer>(File.ReadAllText(file)) : null; } catch { return null; }
    }

    static void WritePointer(string file, GenerationPointer p)
    {
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(p));
        File.Move(tmp, file, true);
    }

    public async Task<SyncResult> SyncAsync(IReleaseSource source, IProgress<SyncProgress>? progress, CancellationToken ct, int concurrency = 4)
    {
        var started = DateTime.UtcNow;
        progress?.Report(new("Reading release", 0, 1, source.Description));
        var inventory = ReleaseInventory.Parse(await source.GetInventoryAsync(ct));
        if (Active?.Revision == inventory.Revision && Stats != null)
            return new SyncResult(false, inventory.Revision, 0, 0, Stats, DateTime.UtcNow - started);

        var staging = Path.Combine(paths.Catalogue, "staging-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Path.Combine(staging, "shared-library"));
        try
        {
            var previous = PreviousFiles();
            int done = 0, downloaded = 0, reused = 0;
            using var gate = new SemaphoreSlim(concurrency);
            await Task.WhenAll(inventory.Files.Select(async file =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var target = Path.Combine(staging, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    if (previous.TryGetValue(file.Path, out var old) && old.Sha == file.DecodedSha256 && File.Exists(old.FullPath))
                    {
                        var bytes = ReleaseInventory.Decode(await File.ReadAllBytesAsync(old.FullPath, ct));
                        ReleaseInventory.Verify(file, bytes);
                        File.Copy(old.FullPath, target, true);
                        Interlocked.Increment(ref reused);
                    }
                    else
                    {
                        var received = await source.GetFileAsync(file.Path, file.DecodedBytes, ct);
                        var decoded = ReleaseInventory.Decode(received);
                        ReleaseInventory.Verify(file, decoded);
                        await File.WriteAllBytesAsync(target, file.Path.EndsWith(".gz") ? Gzip(decoded) : decoded, ct);
                        Interlocked.Increment(ref downloaded);
                    }
                    progress?.Report(new("Downloading catalogue", Interlocked.Increment(ref done), inventory.Files.Count, file.Path));
                }
                finally { gate.Release(); }
            }));

            // The publisher may have replaced files while we were downloading; never activate a mixed generation.
            var again = ReleaseInventory.Parse(await source.GetInventoryAsync(ct));
            if (again.Revision != inventory.Revision)
                throw new MixedReleaseException("The studio published a newer release during the download. The previous catalogue is kept; refresh again.");
            await File.WriteAllBytesAsync(Path.Combine(staging, "desktop-release.json"), inventory.RawBytes, ct);

            var firstInstall = Active == null;
            var stats = await Task.Run(() => CatalogueImporter.Build(staging, Path.Combine(staging, "catalogue.db"), inventory.Revision,
                new SyncRelay(progress, p => { if (p.Stage == "BaseReady" && firstInstall) PreviewDb = p.Detail; }), ct), ct);
            Activate(staging, inventory.Revision);
            return new SyncResult(true, inventory.Revision, downloaded, reused, stats, DateTime.UtcNow - started);
        }
        catch
        {
            PreviewDb = null;
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(staging, true); } catch { }
            throw;
        }
    }

    static byte[] Gzip(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true)) gz.Write(data);
        return ms.ToArray();
    }

    Dictionary<string, (string Sha, string FullPath)> PreviousFiles()
    {
        var result = new Dictionary<string, (string, string)>();
        if (Active == null) return result;
        var folder = Path.Combine(paths.Catalogue, Active.Folder);
        try
        {
            var inv = ReleaseInventory.Parse(File.ReadAllBytes(Path.Combine(folder, "desktop-release.json")));
            foreach (var f in inv.Files) result[f.Path] = (f.DecodedSha256, Path.Combine(folder, f.Path.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch { }
        return result;
    }

    void Activate(string staging, string revision)
    {
        PreviewDb = null;
        var folder = "gen-" + revision[..12] + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];
        for (var attempt = 1; ; attempt++)
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Move(staging, Path.Combine(paths.Catalogue, folder)); break; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(300); }
        }
        var pointer = new GenerationPointer(revision, folder, DateTimeOffset.UtcNow);
        if (Active != null) WritePointer(PreviousFile, Active);
        WritePointer(CurrentFile, pointer);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { folder, Active?.Folder ?? "" };
        foreach (var d in Directory.GetDirectories(paths.Catalogue, "gen-*"))
            if (!keep.Contains(Path.GetFileName(d))) try { Directory.Delete(d, true); } catch (Exception e) { paths.Log("Could not prune " + d + ": " + e.Message); }
        RecoveryNote = null;
        if (!Open()) throw new InvalidDataException("The new catalogue could not be opened after activation.");
    }

    /// <summary>Write a portable snapshot (release inventory plus verified data files) for a PC without internet.</summary>
    public void ExportSnapshot(string zipPath)
    {
        if (Active == null) throw new InvalidOperationException("No catalogue is installed.");
        var folder = Path.Combine(paths.Catalogue, Active.Folder);
        var inv = ReleaseInventory.Parse(File.ReadAllBytes(Path.Combine(folder, "desktop-release.json")));
        var tmp = zipPath + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(Path.Combine(folder, "desktop-release.json"), "desktop-release.json", CompressionLevel.Optimal);
            foreach (var f in inv.Files) zip.CreateEntryFromFile(Path.Combine(folder, f.Path.Replace('/', Path.DirectorySeparatorChar)), f.Path, CompressionLevel.Fastest);
        }
        File.Move(tmp, zipPath, true);
    }

    /// <summary>Import a snapshot exported on another studio PC. Entries are path- and size-checked, then verified like a download.</summary>
    public async Task<SyncResult> ImportSnapshotAsync(string zipPath, IProgress<SyncProgress>? progress, CancellationToken ct)
    {
        var temp = Path.Combine(paths.Catalogue, "staging-snapshot-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                long total = 0;
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith('/')) continue;
                    if (e.FullName != "desktop-release.json" && !ReleaseInventory.IsSafePath(e.FullName)) throw new InvalidDataException("Unexpected file in snapshot: " + e.FullName);
                    total += e.Length;
                    if (e.Length > ReleaseInventory.MaxDecodedFileBytes || total > 2L * 1024 * 1024 * 1024) throw new InvalidDataException("Snapshot is larger than allowed.");
                    var target = Path.GetFullPath(Path.Combine(temp, e.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(Path.GetFullPath(temp) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Path traversal rejected.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target, true);
                }
            }
            return await SyncAsync(new FolderReleaseSource(temp), progress, ct);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    // ----- Queries -----

    SqliteConnection Connect(string? path = null)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path ?? dbPath ?? PreviewDb ?? throw new InvalidOperationException("No catalogue is open."), Mode = SqliteOpenMode.ReadOnly }.ToString());
        c.Open();
        return c;
    }

    static string Meta(SqliteConnection c, string key) => new SqliteCommand("SELECT value FROM meta WHERE key=$k", c) { Parameters = { new SqliteParameter("$k", key) } }.ExecuteScalar() as string ?? "";
    public string Meta(string key) { using var c = Connect(); return Meta(c, key); }

    static (string Where, List<SqliteParameter> Params) Filter(CatalogueQuery q)
    {
        var where = new List<string>();
        var ps = new List<SqliteParameter>();
        void P(string n, object v) => ps.Add(new SqliteParameter(n, v));
        if (q.Section != "all") { where.Add("a.section=$section"); P("$section", q.Section); }
        if (q.Category.Length > 0) { where.Add("a.category=$category"); P("$category", q.Category); }
        if (q.Tree.StartsWith("g:")) { where.Add("a.tree_group=$tg"); P("$tg", q.Tree[2..]); }
        else if (q.Tree.StartsWith("s:") && q.Tree.IndexOf(TreeSep, StringComparison.Ordinal) > 2)
        { var parts = q.Tree[2..].Split(TreeSep, 2); where.Add("a.tree_group=$tg AND a.tree_sub=$ts"); P("$tg", parts[0]); P("$ts", parts[1]); }
        if (q.ChannelKey.Length > 0) { where.Add("a.rowid IN (SELECT rowid FROM asset_channels WHERE channel_key=$channel)"); P("$channel", q.ChannelKey); }
        if (q.Tag.Length > 0) { where.Add("a.rowid IN (SELECT rowid FROM asset_tags WHERE tag=$tag)"); P("$tag", q.Tag); }
        if (q.Room.Length > 0) { where.Add("a.rowid IN (SELECT rowid FROM asset_rooms WHERE room=$room)"); P("$room", q.Room); }
        if (q.Renderer.Length > 0) { where.Add("a.renderer=$renderer"); P("$renderer", q.Renderer); }
        if (q.Review.Length > 0) { where.Add("a.review=$review"); P("$review", q.Review); }
        if (q.Availability.Length > 0) { where.Add("a.availability=$avail"); P("$avail", q.Availability); }
        if (q.OnlyKeys != null) { where.Add("a.key IN (SELECT value FROM json_each($keys))"); P("$keys", JsonSerializer.Serialize(q.OnlyKeys)); }
        var fts = NarrativeModels.Core.Text.FtsQuery(q.Text);
        if (fts.Length > 0) { where.Add("a.rowid IN (SELECT rowid FROM assets_fts WHERE assets_fts MATCH $fts)"); P("$fts", fts); }
        return (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "", ps);
    }

    public Task<(int Total, List<AssetCard> Page)> SearchAsync(CatalogueQuery q, int offset, int limit, CancellationToken ct) => Task.Run(() =>
    {
        using var c = Connect();
        using var reg = ct.Register(() => { try { SQLitePCL.raw.sqlite3_interrupt(c.Handle); } catch { } });
        var (where, ps) = Filter(q);
        using var count = new SqliteCommand("SELECT count(*) FROM assets a" + where, c);
        count.Parameters.AddRange(ps.Select(p => new SqliteParameter(p.ParameterName, p.Value)));
        var total = Convert.ToInt32(count.ExecuteScalar());
        ct.ThrowIfCancellationRequested();
        var order = q.Sort == "name" ? " ORDER BY a.name COLLATE NOCASE, a.rowid" : " ORDER BY a.date DESC, a.rowid";
        using var cmd = new SqliteCommand("SELECT key,name,type,section,category,subcategory,image,channel,source_count,action_url,action_label,review,conflict,tags_line,ifnull(tree_group,''),ifnull(tree_sub,'') FROM assets a" + where + order + " LIMIT $limit OFFSET $offset", c);
        cmd.Parameters.AddRange(ps.Select(p => new SqliteParameter(p.ParameterName, p.Value)));
        cmd.Parameters.AddWithValue("$limit", limit); cmd.Parameters.AddWithValue("$offset", offset);
        var list = new List<AssetCard>(limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new AssetCard(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.GetString(7), r.GetInt32(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetInt32(12) == 1, r.GetString(13), r.GetString(14), r.GetString(15)));
        ct.ThrowIfCancellationRequested();
        return (total, list);
    }, ct);

    public NormalizedAsset? GetAsset(string key)
    {
        using var c = Connect();
        var raw = new SqliteCommand("SELECT raw FROM assets WHERE key=$k", c) { Parameters = { new SqliteParameter("$k", key) } }.ExecuteScalar() as string;
        return raw == null ? null : AssetNormalizer.Normalize((JsonObject)JsonNode.Parse(raw)!);
    }

    public HashSet<string> ExistingKeys(IEnumerable<string> keys)
    {
        using var c = Connect();
        var cmd = new SqliteCommand("SELECT key FROM assets WHERE key IN (SELECT value FROM json_each($k))", c);
        cmd.Parameters.AddWithValue("$k", JsonSerializer.Serialize(keys.Distinct().ToList()));
        var set = new HashSet<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) set.Add(r.GetString(0));
        return set;
    }

    public Dictionary<string, string> Aliases()
    {
        using var c = Connect();
        var d = new Dictionary<string, string>();
        using var r = new SqliteCommand("SELECT old_key,new_key FROM aliases", c).ExecuteReader();
        while (r.Read()) d[r.GetString(0)] = r.GetString(1);
        return d;
    }

    public Dictionary<string, int> SectionCounts()
    {
        var d = new Dictionary<string, int> { ["all"] = Stats?.Total ?? 0 };
        if (Stats != null) { foreach (var (k, v) in Stats.BySection) d[k] = v; return d; }
        foreach (var f in Facets("SELECT section,count(*) FROM assets GROUP BY section")) { d[f.Value] = f.Count; d["all"] += f.Count; }
        return d;
    }

    List<Facet> Facets(string sql, Func<string, string>? label = null, params SqliteParameter[] ps)
    {
        using var c = Connect();
        using var cmd = new SqliteCommand(sql, c);
        cmd.Parameters.AddRange(ps);
        var list = new List<Facet>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) { var v = r.GetString(0); list.Add(new Facet(v, label?.Invoke(v) ?? v, r.GetInt32(1))); }
        return list;
    }

    /// <summary>Category choices valid for the selected section (app.js populateCategories()).</summary>
    public List<Facet> Categories(string section) => section == "all"
        ? Facets("SELECT category,count(*) FROM assets GROUP BY category ORDER BY category")
        : Facets("SELECT category,count(*) FROM assets WHERE section=$s GROUP BY category ORDER BY category", null, new SqliteParameter("$s", section));

    public const string TreeSep = " › ";

    /// <summary>Category tree for a section: groups in catalogue order, subcategories by size with "Other…" last.</summary>
    public List<(string Group, int Count, List<(string Sub, int Count)> Subs)> Tree(string section)
    {
        using var c = Connect();
        var order = Meta(c, "treeOrder").Split('\u001f').ToList();
        var cmd = new SqliteCommand("SELECT tree_group,tree_sub,count(*) FROM assets" + (section == "all" ? "" : " WHERE section=$s") + " GROUP BY tree_group,tree_sub", c);
        cmd.Parameters.AddWithValue("$s", section);
        var rows = new List<(string G, string S, int N)>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add((r.IsDBNull(0) ? "Unclassified" : r.GetString(0), r.IsDBNull(1) ? "Needs review" : r.GetString(1), r.GetInt32(2)));
        static int Last(string s) => s.StartsWith("Other") || s.StartsWith("Needs") || s.StartsWith("Miscellaneous") ? 1 : 0;
        return rows.GroupBy(x => x.G)
            .OrderBy(g => order.IndexOf(g.Key) is var i && i >= 0 ? i : 999).ThenBy(g => g.Key)
            .Select(g => (g.Key, g.Sum(x => x.N), g.OrderBy(x => Last(x.S)).ThenByDescending(x => x.N).ThenBy(x => x.S).Select(x => (x.S, x.N)).ToList()))
            .ToList();
    }

    public List<Facet> Channels() => Facets("SELECT c.key||char(31)||c.name, count(*) FROM asset_channels ac JOIN channels c ON c.key=ac.channel_key GROUP BY c.key ORDER BY c.name")
        .Select(f => { var p = f.Value.Split('\u001f'); return new Facet(p[0], p[1], f.Count); }).ToList();

    public List<Facet> Tags(int top = 1500) => Facets($"SELECT tag,n FROM (SELECT tag,count(*) n FROM asset_tags GROUP BY tag ORDER BY n DESC LIMIT {top}) ORDER BY tag");
    public List<Facet> Renderers() => Facets("SELECT renderer,count(*) FROM assets GROUP BY renderer ORDER BY renderer");
    public List<Facet> Rooms() => Facets("SELECT room,count(*) FROM asset_rooms GROUP BY room ORDER BY room");

    public JsonObject? Document(string name)
    {
        using var c = Connect();
        var json = new SqliteCommand("SELECT json FROM documents WHERE name=$n", c) { Parameters = { new SqliteParameter("$n", name) } }.ExecuteScalar() as string;
        return json == null ? null : JsonNode.Parse(json) as JsonObject;
    }
}

/// <summary>Synchronous progress relay: forwards to the caller's progress and lets the store observe stages in order.</summary>
sealed class SyncRelay(IProgress<SyncProgress>? inner, Action<SyncProgress> observe) : IProgress<SyncProgress>
{
    public void Report(SyncProgress value) { observe(value); inner?.Report(value); }
}
