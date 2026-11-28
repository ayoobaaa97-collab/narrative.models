using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace NarrativeModels.Core;

public sealed record CatalogueStats(int Total, int BaseRecords, int SharedRecords, int Quarantined, int FabListings, int Channels, IReadOnlyDictionary<string, int> BySection);

/// <summary>
/// Builds a catalogue database from a verified, staged release folder. Every file in the folder has already been
/// checked against desktop-release.json; files may be stored gzip-compressed and are decoded by magic bytes.
/// </summary>
public static class CatalogueImporter
{
    public const int DbSchema = 2;   // 2: category tree columns

    public static byte[] ReadDecoded(string folder, string relPath) =>
        ReleaseInventory.Decode(File.ReadAllBytes(Path.Combine(folder, relPath.Replace('/', Path.DirectorySeparatorChar))));

    public static CatalogueStats Build(string folder, string dbPath, string revision, IProgress<SyncProgress>? progress = null, CancellationToken ct = default)
    {
        if (File.Exists(dbPath)) File.Delete(dbPath);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        db.Open();
        Exec(db, "PRAGMA page_size=8192; PRAGMA journal_mode=WAL; PRAGMA synchronous=OFF; PRAGMA temp_store=MEMORY;");
        Exec(db, Schema);
        var tx = db.BeginTransaction();
        var commands = new List<SqliteCommand>();
        Created = commands;
        var insert = Prepare(db, tx, "INSERT INTO assets(key,name,type,section,category,source_category,subcategory,review,renderer,availability,date,image,shared,conflict,model_id,channel,action_url,action_label,detail_shard,raw,tags_line,source_count,tree_group,tree_sub) VALUES($key,$name,$type,$section,$category,$scat,$sub,$review,$renderer,$avail,$date,$image,$shared,$conflict,$mid,$channel,$aurl,$alabel,$shard,$raw,$tags,$scount,$tg,$ts)",
            "$key", "$name", "$type", "$section", "$category", "$scat", "$sub", "$review", "$renderer", "$avail", "$date", "$image", "$shared", "$conflict", "$mid", "$channel", "$aurl", "$alabel", "$shard", "$raw", "$tags", "$scount", "$tg", "$ts");
        var fts = Prepare(db, tx, "INSERT INTO assets_fts(rowid,text) VALUES($rowid,$text)", "$rowid", "$text");
        var tag = Prepare(db, tx, "INSERT OR IGNORE INTO asset_tags(tag,rowid) VALUES($a,$r)", "$a", "$r");
        var room = Prepare(db, tx, "INSERT OR IGNORE INTO asset_rooms(room,rowid) VALUES($a,$r)", "$a", "$r");
        var chan = Prepare(db, tx, "INSERT OR IGNORE INTO asset_channels(channel_key,rowid) VALUES($a,$r)", "$a", "$r");
        var channelNames = new Dictionary<string, string>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        long rowid = 0;

        void Add(NormalizedAsset a, JsonObject raw)
        {
            if (!keys.Add(a.Key)) throw new InvalidDataException("Duplicate catalogue key " + a.Key);
            rowid++;
            var action = AssetNormalizer.PrimaryAction(a);
            var p = insert.Parameters;
            p["$key"].Value = a.Key; p["$name"].Value = a.Name; p["$type"].Value = a.Type; p["$section"].Value = a.Section;
            p["$category"].Value = a.Category; p["$scat"].Value = a.SourceCategory; p["$sub"].Value = a.Subcategory; p["$review"].Value = a.Review;
            p["$renderer"].Value = a.Renderer; p["$avail"].Value = a.Availability; p["$date"].Value = a.Date; p["$image"].Value = a.Image;
            p["$shared"].Value = a.Shared ? 1 : 0; p["$conflict"].Value = a.IdentityConflict ? 1 : 0; p["$mid"].Value = a.ModelId;
            p["$channel"].Value = a.PrimarySource()?.Channel ?? "Source unavailable"; p["$aurl"].Value = action.Url; p["$alabel"].Value = action.Label;
            p["$shard"].Value = a.DetailShard; p["$raw"].Value = raw.ToJsonString();
            var tagsLine = string.Join(" · ", a.Tags.Take(3));
            p["$tags"].Value = tagsLine.Length > 0 ? tagsLine : a.Subcategory.Length > 0 ? a.Subcategory : Taxonomy.TypeLabel(a.Type);
            p["$scount"].Value = a.Sources.Count;
            p["$tg"].Value = a.TreeGroup; p["$ts"].Value = a.TreeSub;
            insert.ExecuteNonQuery();
            fts.Parameters["$rowid"].Value = rowid; fts.Parameters["$text"].Value = a.SearchText; fts.ExecuteNonQuery();
            foreach (var t in a.Tags.Distinct()) { tag.Parameters["$a"].Value = t; tag.Parameters["$r"].Value = rowid; tag.ExecuteNonQuery(); }
            foreach (var r in a.Rooms) { room.Parameters["$a"].Value = r; room.Parameters["$r"].Value = rowid; room.ExecuteNonQuery(); }
            foreach (var s in a.Sources)
            {
                channelNames.TryAdd(s.Key, s.Channel);
                chan.Parameters["$a"].Value = s.Key; chan.Parameters["$r"].Value = rowid; chan.ExecuteNonQuery();
            }
        }

        // 1. Base catalogue: reviewed and source records with manual corrections already applied by the publisher.
        progress?.Report(new("Importing base catalogue", 0, 1));
        var catalog = JsonNode.Parse(ReadDecoded(folder, "catalog.json")) as JsonObject ?? throw new InvalidDataException("catalog.json is not an object.");
        var aliasInsert = Prepare(db, tx, "INSERT OR IGNORE INTO aliases(old_key,new_key) VALUES($o,$n)", "$o", "$n");
        int baseCount = 0;
        var legacy = new List<(string Old, string New)>();
        foreach (var node in catalog["models"] as JsonArray ?? [])
        {
            if (node is not JsonObject x || x["id"] is null) continue;
            var a = AssetNormalizer.Normalize(x);
            Add(a, x);
            baseCount++;
            foreach (var old in a.LegacyIds) legacy.Add((old, a.Key));
        }
        ct.ThrowIfCancellationRequested();
        // Commit the base catalogue so a first-time install can browse it while the shared library imports.
        tx.Commit();
        tx = db.BeginTransaction();
        foreach (var c in commands) c.Transaction = tx;
        progress?.Report(new("BaseReady", baseCount, baseCount, dbPath));

        // 2. Shared library: tuple-v1 index shards joined to their detail shard by catalogue key.
        var manifest = SharedManifest.Parse(ReadDecoded(folder, "shared-library/manifest.json"));
        var detailCache = new Dictionary<int, Dictionary<string, JsonObject>>();
        var detailOrder = new Queue<int>();
        Dictionary<string, JsonObject> Details(int shard)
        {
            if (detailCache.TryGetValue(shard, out var d)) return d;
            var name = "details-" + shard.ToString("000") + ".json.gz";
            if (!manifest.DetailFiles.Contains(name)) throw new InvalidDataException("Index references missing detail shard " + name);
            d = (JsonNode.Parse(ReadDecoded(folder, "shared-library/" + name)) as JsonArray ?? [])
                .OfType<JsonObject>().ToDictionary(r => AssetNormalizer.SharedKey(r["id"]!.GetValue<string>()), r => r);
            detailCache[shard] = d; detailOrder.Enqueue(shard);
            if (detailOrder.Count > 6) detailCache.Remove(detailOrder.Dequeue());
            return d;
        }
        int shared = 0, missingDetails = 0, fileNo = 0;
        foreach (var file in manifest.IndexFiles)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new("Importing shared library", ++fileNo, manifest.IndexFiles.Count, file));
            foreach (var row in JsonNode.Parse(ReadDecoded(folder, "shared-library/" + file)) as JsonArray ?? [])
            {
                if (row is not JsonArray tuple) throw new InvalidDataException("Unexpected index row in " + file);
                var x = AssetNormalizer.ExpandShared(tuple, manifest);
                var shard = int.Parse(x["externalDetail"]!.GetValue<string>().AsSpan("shared-library/details-".Length, 3));
                if (Details(shard).TryGetValue(x["id"]!.GetValue<string>(), out var detail)) AssetNormalizer.MergeSharedDetail(x, detail);
                else missingDetails++;
                Add(AssetNormalizer.Normalize(x), x);
                shared++;
            }
        }
        if (missingDetails > 0) throw new InvalidDataException($"{missingDetails} shared records have no entry in their referenced detail shard.");
        if (manifest.ImportedRecords != 0 && shared != manifest.ImportedRecords)
            throw new InvalidDataException($"Shared library has {shared} records; manifest states {manifest.ImportedRecords}.");
        if (manifest.TotalCatalogueRecords != 0 && baseCount + shared != manifest.TotalCatalogueRecords)
            throw new InvalidDataException($"Catalogue has {baseCount + shared} records; manifest states {manifest.TotalCatalogueRecords}.");

        // Aliases resolve only when the old key is not itself a current record (app.js migrate()).
        foreach (var (old, @new) in legacy)
            if (!keys.Contains(old)) { aliasInsert.Parameters["$o"].Value = old; aliasInsert.Parameters["$n"].Value = @new; aliasInsert.ExecuteNonQuery(); }

        // 3. Coverage, resource directory and Fab listings are stored as published JSON documents.
        var docs = Prepare(db, tx, "INSERT INTO documents(name,json) VALUES($n,$j)", "$n", "$j");
        foreach (var doc in new[] { "channels.json", "resources.json", "fab-resources.json" })
        {
            var path = Path.Combine(folder, doc);
            if (!File.Exists(path)) continue;
            var bytes = ReadDecoded(folder, doc);
            using (JsonDocument.Parse(bytes)) { }
            docs.Parameters["$n"].Value = doc; docs.Parameters["$j"].Value = System.Text.Encoding.UTF8.GetString(bytes); docs.ExecuteNonQuery();
        }
        var cn = Prepare(db, tx, "INSERT INTO channels(key,name) VALUES($k,$n)", "$k", "$n");
        foreach (var (k, n) in channelNames) { cn.Parameters["$k"].Value = k; cn.Parameters["$n"].Value = n; cn.ExecuteNonQuery(); }
        var fab = (JsonNode.Parse(File.Exists(Path.Combine(folder, "fab-resources.json")) ? ReadDecoded(folder, "fab-resources.json") : "{}"u8.ToArray()) as JsonObject)?["items"] as JsonArray;

        var meta = Prepare(db, tx, "INSERT INTO meta(key,value) VALUES($k,$v)", "$k", "$v");
        void Meta(string k, object v) { meta.Parameters["$k"].Value = k; meta.Parameters["$v"].Value = v.ToString(); meta.ExecuteNonQuery(); }
        Meta("schema", DbSchema); Meta("revision", revision); Meta("importedAt", DateTimeOffset.UtcNow.ToString("o"));
        Meta("baseRecords", baseCount); Meta("sharedRecords", shared); Meta("quarantined", manifest.QuarantinedRecords);
        Meta("fabListings", fab?.Count ?? 0); Meta("sharedOrigin", manifest.Origin);
        Meta("treeOrder", string.Join("\u001f", manifest.TreeGroupOrder));
        tx.Commit();
        tx.Dispose();
        Created = null;
        progress?.Report(new("Indexing", 1, 1));
        Exec(db, "CREATE INDEX ix_assets_section_date ON assets(section,date DESC); CREATE INDEX ix_assets_date ON assets(date DESC); CREATE INDEX ix_assets_key ON assets(key); CREATE INDEX ix_assets_category ON assets(section,category); CREATE INDEX ix_assets_tree ON assets(section,tree_group,tree_sub); INSERT INTO assets_fts(assets_fts) VALUES('optimize'); ANALYZE;");
        var stats = Validate(db);
        // Leave a single-file database; readers of the base-ready preview may still hold it, which is harmless.
        try { SqliteConnection.ClearAllPools(); Exec(db, "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode=DELETE;"); } catch (SqliteException) { }
        return stats;
    }

    /// <summary>Post-import checks before a generation may become active.</summary>
    public static CatalogueStats Validate(SqliteConnection db)
    {
        long Scalar(string sql) => Convert.ToInt64(new SqliteCommand(sql, db).ExecuteScalar() ?? 0);
        string Meta(string k) => new SqliteCommand($"SELECT value FROM meta WHERE key='{k}'", db).ExecuteScalar() as string ?? "0";
        if (Meta("schema") != DbSchema.ToString()) throw new OutdatedCatalogueException($"Local catalogue schema {Meta("schema")} predates schema {DbSchema}.");
        var total = (int)Scalar("SELECT count(*) FROM assets");
        if (Scalar("SELECT count(DISTINCT key) FROM assets") != total) throw new InvalidDataException("Catalogue keys are not unique.");
        if (Scalar("SELECT count(*) FROM assets_fts") != total) throw new InvalidDataException("Search index does not cover every record.");
        if (Scalar("SELECT count(*) FROM assets WHERE shared=1 AND detail_shard<0") > 0) throw new InvalidDataException("Shared records without detail shard.");
        if (Scalar("SELECT count(*) FROM aliases a JOIN assets b ON b.key=a.old_key") > 0) throw new InvalidDataException("An alias shadows a current record.");
        if (Scalar("SELECT count(*) FROM aliases a LEFT JOIN assets b ON b.key=a.new_key WHERE b.key IS NULL") > 0) throw new InvalidDataException("An alias points to a missing record.");
        // Sample image origins: only accepted preview forms may be stored.
        if (Scalar("SELECT count(*) FROM assets WHERE image<>'' AND image NOT LIKE 'images/%' AND image NOT LIKE 'https://i7amood1997-arch.github.io/Telegram-library/thumbs/%'") > 0)
            throw new InvalidDataException("Unexpected preview origin.");
        var bySection = new Dictionary<string, int>();
        using (var r = new SqliteCommand("SELECT section,count(*) FROM assets GROUP BY section", db).ExecuteReader())
            while (r.Read()) bySection[r.GetString(0)] = r.GetInt32(1);
        if (bySection.Values.Sum() != total) throw new InvalidDataException("Section counts do not add up.");
        using (var check = new SqliteCommand("PRAGMA quick_check", db).ExecuteReader())
            if (check.Read() && check.GetString(0) != "ok") throw new InvalidDataException("Catalogue database integrity check failed.");
        return new CatalogueStats(total, int.Parse(Meta("baseRecords")), int.Parse(Meta("sharedRecords")), int.Parse(Meta("quarantined")),
            int.Parse(Meta("fabListings")), (int)Scalar("SELECT count(*) FROM channels"), bySection);
    }

    const string Schema = """
        CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT) WITHOUT ROWID;
        CREATE TABLE assets(rowid INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, name TEXT, type TEXT, section TEXT, category TEXT, source_category TEXT,
          subcategory TEXT, review TEXT, renderer TEXT, availability TEXT, date TEXT, image TEXT, shared INTEGER, conflict INTEGER, model_id TEXT,
          channel TEXT, action_url TEXT, action_label TEXT, detail_shard INTEGER, raw TEXT, tags_line TEXT, source_count INTEGER, tree_group TEXT, tree_sub TEXT);
        CREATE VIRTUAL TABLE assets_fts USING fts5(text, content='', contentless_delete=1, tokenize="unicode61 remove_diacritics 2");
        CREATE TABLE asset_tags(tag TEXT, rowid INTEGER, PRIMARY KEY(tag,rowid)) WITHOUT ROWID;
        CREATE TABLE asset_rooms(room TEXT, rowid INTEGER, PRIMARY KEY(room,rowid)) WITHOUT ROWID;
        CREATE TABLE asset_channels(channel_key TEXT, rowid INTEGER, PRIMARY KEY(channel_key,rowid)) WITHOUT ROWID;
        CREATE TABLE channels(key TEXT PRIMARY KEY, name TEXT) WITHOUT ROWID;
        CREATE TABLE aliases(old_key TEXT PRIMARY KEY, new_key TEXT) WITHOUT ROWID;
        CREATE TABLE documents(name TEXT PRIMARY KEY, json TEXT) WITHOUT ROWID;
        """;

    [ThreadStatic] static List<SqliteCommand>? Created;

    static void Exec(SqliteConnection db, string sql) { using var c = new SqliteCommand(sql, db); c.ExecuteNonQuery(); }

    static SqliteCommand Prepare(SqliteConnection db, SqliteTransaction tx, string sql, params string[] names)
    {
        var c = new SqliteCommand(sql, db, tx);
        Created?.Add(c);
        foreach (var n in names) c.Parameters.Add(new SqliteParameter(n, null));
        c.Prepare();
        return c;
    }
}

/// <summary>The local catalogue was built by an older app version; rebuild it from its own verified release files.</summary>
public sealed class OutdatedCatalogueException(string message) : Exception(message);
