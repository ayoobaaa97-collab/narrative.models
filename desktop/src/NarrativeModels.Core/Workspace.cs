using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace NarrativeModels.Core;

public sealed class ProjectItem
{
    public int Quantity { get; set; } = 1;
    public string Status { get; set; } = "Shortlisted";
    public string Notes { get; set; } = "";
}

public sealed class Project
{
    public required string Id { get; init; }
    public string Name { get; set; } = "Untitled project";
    public string CreatedAt { get; init; } = DateTimeOffset.UtcNow.ToString("o");
    public string Status { get; set; } = "Active";
    public Dictionary<string, ProjectItem> Items { get; } = new();
}

public sealed record PersonalReview(string Status, string Notes, string UpdatedAt);

/// <summary>
/// The staff member's private workspace (favourites, projects, reviews, notes, retained references), stored in its
/// own SQLite database under the Windows user's LocalAppData. Compatible with the website's version 2 backup.
/// </summary>
public sealed class WorkspaceStore
{
    public static readonly string[] ItemStatuses = ["Shortlisted", "Approved", "Alternative", "Rejected"];
    public static readonly string[] ProjectStatuses = ["Active", "On hold", "Issued", "Complete"];
    public static readonly string[] ReviewStatuses = ["", "To review", "Approved", "Rejected"];

    readonly string dbPath;
    public HashSet<string> Favourites { get; } = new(StringComparer.Ordinal);
    public List<Project> Projects { get; } = [];
    public Dictionary<string, PersonalReview> Personal { get; } = new();
    public Dictionary<string, JsonObject> Snapshots { get; } = new();
    public Dictionary<string, string> LocalFiles { get; } = new();
    public HashSet<string> AcquiredListings { get; } = new();
    public string ActiveProjectId { get; set; } = "";
    public string Density { get; set; } = "medium";
    public Project ActiveProject => Projects.FirstOrDefault(p => p.Id == ActiveProjectId) ?? Projects[0];

    public WorkspaceStore(string dbPath)
    {
        this.dbPath = dbPath;
        using var c = Connect();
        Exec(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS favourites(id TEXT PRIMARY KEY, added_at TEXT);
            CREATE TABLE IF NOT EXISTS projects(id TEXT PRIMARY KEY, name TEXT, created_at TEXT, status TEXT, sort INTEGER);
            CREATE TABLE IF NOT EXISTS project_items(project_id TEXT, asset_id TEXT, quantity INTEGER, status TEXT, notes TEXT, PRIMARY KEY(project_id, asset_id));
            CREATE TABLE IF NOT EXISTS personal(asset_id TEXT PRIMARY KEY, status TEXT, notes TEXT, updated_at TEXT);
            CREATE TABLE IF NOT EXISTS snapshots(asset_id TEXT PRIMARY KEY, json TEXT);
            CREATE TABLE IF NOT EXISTS local_files(listing_id TEXT PRIMARY KEY, path TEXT, mapped_at TEXT);
            CREATE TABLE IF NOT EXISTS fab_state(listing_id TEXT PRIMARY KEY, acquired INTEGER, updated_at TEXT);
            CREATE TABLE IF NOT EXISTS kv(key TEXT PRIMARY KEY, value TEXT);
            """);
        Load(c);
        if (Projects.Count == 0) { Projects.Add(NewProject("My first project")); ActiveProjectId = Projects[0].Id; Save(); }
        if (Projects.All(p => p.Id != ActiveProjectId)) ActiveProjectId = Projects[0].Id;
    }

    SqliteConnection Connect()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string, object?)[] ps)
    {
        using var cmd = new SqliteCommand(sql, c, tx);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    void Load(SqliteConnection c)
    {
        using (var r = new SqliteCommand("SELECT id FROM favourites", c).ExecuteReader()) while (r.Read()) Favourites.Add(r.GetString(0));
        using (var r = new SqliteCommand("SELECT id,name,created_at,status FROM projects ORDER BY sort,created_at", c).ExecuteReader())
            while (r.Read()) Projects.Add(new Project { Id = r.GetString(0), Name = r.GetString(1), CreatedAt = r.GetString(2), Status = r.IsDBNull(3) ? "Active" : r.GetString(3) });
        using (var r = new SqliteCommand("SELECT project_id,asset_id,quantity,status,notes FROM project_items", c).ExecuteReader())
            while (r.Read())
                Projects.FirstOrDefault(p => p.Id == r.GetString(0))?.Items.TryAdd(r.GetString(1), new ProjectItem { Quantity = r.GetInt32(2), Status = r.GetString(3), Notes = r.GetString(4) });
        using (var r = new SqliteCommand("SELECT asset_id,status,notes,updated_at FROM personal", c).ExecuteReader())
            while (r.Read()) Personal[r.GetString(0)] = new PersonalReview(r.GetString(1), r.GetString(2), r.GetString(3));
        using (var r = new SqliteCommand("SELECT asset_id,json FROM snapshots", c).ExecuteReader())
            while (r.Read()) if (JsonNode.Parse(r.GetString(1)) is JsonObject o) Snapshots[r.GetString(0)] = o;
        using (var r = new SqliteCommand("SELECT listing_id,path FROM local_files", c).ExecuteReader()) while (r.Read()) LocalFiles[r.GetString(0)] = r.GetString(1);
        using (var r = new SqliteCommand("SELECT listing_id FROM fab_state WHERE acquired=1", c).ExecuteReader()) while (r.Read()) AcquiredListings.Add(r.GetString(0));
        using (var r = new SqliteCommand("SELECT key,value FROM kv", c).ExecuteReader())
            while (r.Read())
            {
                if (r.GetString(0) == "activeProjectId") ActiveProjectId = r.GetString(1);
                if (r.GetString(0) == "density") Density = NormaliseDensity(r.GetString(1));
            }
    }

    /// <summary>Persist the whole workspace in one transaction (the workspace is small; this keeps saves atomic).</summary>
    public void Save()
    {
        using var c = Connect();
        using var tx = c.BeginTransaction();
        foreach (var t in new[] { "favourites", "projects", "project_items", "personal", "snapshots", "local_files", "fab_state", "kv" }) Exec(c, "DELETE FROM " + t, tx);
        var now = DateTimeOffset.UtcNow.ToString("o");
        foreach (var f in Favourites) Exec(c, "INSERT INTO favourites VALUES($i,$a)", tx, ("$i", f), ("$a", now));
        var sort = 0;
        foreach (var p in Projects)
        {
            Exec(c, "INSERT INTO projects VALUES($i,$n,$c,$s,$o)", tx, ("$i", p.Id), ("$n", p.Name), ("$c", p.CreatedAt), ("$s", p.Status), ("$o", sort++));
            foreach (var (id, it) in p.Items) Exec(c, "INSERT INTO project_items VALUES($p,$a,$q,$s,$n)", tx, ("$p", p.Id), ("$a", id), ("$q", it.Quantity), ("$s", it.Status), ("$n", it.Notes));
        }
        foreach (var (id, v) in Personal) Exec(c, "INSERT INTO personal VALUES($a,$s,$n,$u)", tx, ("$a", id), ("$s", v.Status), ("$n", v.Notes), ("$u", v.UpdatedAt));
        foreach (var (id, v) in Snapshots) Exec(c, "INSERT INTO snapshots VALUES($a,$j)", tx, ("$a", id), ("$j", v.ToJsonString()));
        foreach (var (id, v) in LocalFiles) Exec(c, "INSERT INTO local_files VALUES($a,$p,$t)", tx, ("$a", id), ("$p", v), ("$t", now));
        foreach (var id in AcquiredListings) Exec(c, "INSERT INTO fab_state VALUES($a,1,$t)", tx, ("$a", id), ("$t", now));
        Exec(c, "INSERT INTO kv VALUES('activeProjectId',$v)", tx, ("$v", ActiveProjectId));
        Exec(c, "INSERT INTO kv VALUES('density',$v)", tx, ("$v", Density));
        tx.Commit();
    }

    /// <summary>Card size: small, medium or large (older "compact"/"comfortable" values map to medium/large).</summary>
    public static string NormaliseDensity(string? v) => v switch { "small" or "medium" or "large" => v, "comfortable" => "large", _ => "medium" };

    public static Project NewProject(string name, string? id = null) =>
        new() { Id = id ?? "p-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("x") + "-" + Guid.NewGuid().ToString("N")[..5], Name = string.IsNullOrWhiteSpace(name) ? "Untitled project" : name.Trim() };

    public void Remember(NormalizedAsset? x)
    {
        if (x == null) return;
        var s = x.PrimarySource();
        Snapshots[x.Key] = new JsonObject
        {
            ["id"] = x.Key, ["name"] = x.Name, ["category"] = x.Category, ["assetType"] = x.Type, ["image"] = x.Image,
            ["source"] = s?.Source ?? "", ["channel"] = s?.Channel ?? "",
        };
    }

    public bool ToggleFavourite(string id, NormalizedAsset? asset)
    {
        var on = !Favourites.Remove(id);
        if (on) Favourites.Add(id);
        Remember(asset); Save();
        return on;
    }

    public bool ToggleProjectItem(string id, NormalizedAsset? asset)
    {
        var p = ActiveProject;
        var on = !p.Items.Remove(id);
        if (on) p.Items[id] = new ProjectItem();
        Remember(asset); Save();
        return on;
    }

    public void UpdateItem(string id, int? quantity = null, string? status = null, string? notes = null)
    {
        if (!ActiveProject.Items.TryGetValue(id, out var it)) return;
        if (quantity != null) it.Quantity = Math.Clamp(quantity.Value, 1, 9999);
        if (status != null && ItemStatuses.Contains(status)) it.Status = status;
        if (notes != null) it.Notes = notes;
        Save();
    }

    public void SetPersonal(NormalizedAsset asset, string status, string notes)
    {
        Personal[asset.Key] = new PersonalReview(ReviewStatuses.Contains(status) ? status : "", notes, DateTimeOffset.UtcNow.ToString("o"));
        Remember(asset); Save();
    }

    // ----- Backup v2 (website-compatible) -----

    public JsonObject ExportBackup() => new()
    {
        ["version"] = 2,
        ["exportedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
        ["favourites"] = new JsonArray(Favourites.Select(f => (JsonNode)f).ToArray()),
        ["projects"] = new JsonArray(Projects.Select(p => (JsonNode)new JsonObject
        {
            ["id"] = p.Id, ["name"] = p.Name, ["createdAt"] = p.CreatedAt,
            ["items"] = new JsonObject(p.Items.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonObject
            { ["quantity"] = kv.Value.Quantity, ["status"] = kv.Value.Status, ["notes"] = kv.Value.Notes }))),
        }).ToArray()),
        ["activeProjectId"] = ActiveProjectId,
        ["personal"] = new JsonObject(Personal.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonObject
        { ["status"] = kv.Value.Status, ["notes"] = kv.Value.Notes, ["updatedAt"] = kv.Value.UpdatedAt }))),
        ["snapshots"] = new JsonObject(Snapshots.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value.DeepClone()))),
        ["density"] = Density,
        // Desktop-only extensions; the website ignores unknown keys when restoring.
        ["desktop"] = new JsonObject
        {
            ["projectStatus"] = new JsonObject(Projects.Select(p => KeyValuePair.Create(p.Id, (JsonNode?)p.Status))),
            ["acquiredFabListings"] = new JsonArray(AcquiredListings.Select(a => (JsonNode)a).ToArray()),
        },
    };

    static string Txt(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    static Project? ValidProject(JsonNode? node)
    {
        if (node is not JsonObject v || Txt(v["id"]) is not { Length: > 0 } id) return null;
        var p = NewProject(Txt(v["name"]), id);
        if (v["items"] is JsonObject items)
            foreach (var (key, value) in items)
            {
                var x = value as JsonObject;
                var q = x?["quantity"] is JsonValue qv && (qv.TryGetValue<double>(out var d) || double.TryParse(Txt(qv), out d)) ? (int)d : 1;
                var status = Txt(x?["status"]);
                p.Items[key] = new ProjectItem { Quantity = Math.Clamp(q < 1 ? 1 : q, 1, 9999), Status = ItemStatuses.Contains(status) ? status : "Shortlisted", Notes = Txt(x?["notes"]) };
            }
        return p;
    }

    /// <summary>Merge a version 2 backup (app.js restore()): existing favourites and project items are retained; repeating it is safe.</summary>
    public string Restore(JsonNode? value, IReadOnlyDictionary<string, string> aliases, Func<string, NormalizedAsset?>? lookup = null)
    {
        if (value is not JsonObject b || b["version"]?.GetValueKind() != JsonValueKind.Number || b["version"]!.GetValue<double>() != 2
            || b["favourites"] is not JsonArray favs || b["projects"] is not JsonArray projects)
            throw new InvalidDataException("This is not a supported workspace backup.");
        int addedFav = 0, addedProjects = 0, addedItems = 0;
        foreach (var f in favs.Select(Txt).Where(s => s.Length > 0)) if (Favourites.Add(f)) addedFav++;
        foreach (var node in projects)
        {
            var incoming = ValidProject(node);
            if (incoming == null) continue;
            var p = Projects.FirstOrDefault(x => x.Id == incoming.Id);
            if (p == null) { Projects.Add(incoming); addedProjects++; addedItems += incoming.Items.Count; continue; }
            foreach (var (id, item) in incoming.Items) if (p.Items.TryAdd(id, item)) addedItems++;
        }
        if (b["personal"] is JsonObject personal)
            foreach (var (id, v) in personal)
                if (!Personal.ContainsKey(id) && v is JsonObject o) Personal[id] = new PersonalReview(Txt(o["status"]), Txt(o["notes"]), Txt(o["updatedAt"]));
        if (b["snapshots"] is JsonObject snaps)
            foreach (var (id, v) in snaps) if (!Snapshots.ContainsKey(id) && v is JsonObject o) Snapshots[id] = (JsonObject)o.DeepClone();
        if (b["desktop"]?["projectStatus"] is JsonObject ps)
            foreach (var (id, v) in ps) { var p = Projects.FirstOrDefault(x => x.Id == id); if (p != null && ProjectStatuses.Contains(Txt(v))) p.Status = Txt(v); }
        if (b["desktop"]?["acquiredFabListings"] is JsonArray acq) foreach (var a in acq.Select(Txt).Where(s => s.Length > 0)) AcquiredListings.Add(a);
        Migrate(aliases, lookup);
        return $"Backup merged: {addedFav} favourites, {addedProjects} projects and {addedItems} project items added. Existing favourites and project items were retained.";
    }

    /// <summary>Resolve legacy keys to their current record (app.js migrate()); unresolved references are kept as they are.</summary>
    public void Migrate(IReadOnlyDictionary<string, string> aliases, Func<string, NormalizedAsset?>? lookup = null)
    {
        string Resolve(string id) => aliases.TryGetValue(id, out var n) ? n : id;
        var favs = Favourites.Select(Resolve).ToList();
        Favourites.Clear(); foreach (var f in favs) Favourites.Add(f);
        foreach (var p in Projects)
        {
            var merged = new Dictionary<string, ProjectItem>();
            foreach (var (old, item) in p.Items)
            {
                var id = Resolve(old);
                if (!merged.TryGetValue(id, out var cur)) merged[id] = item;
                else merged[id] = new ProjectItem { Quantity = Math.Max(cur.Quantity, item.Quantity), Status = cur.Status, Notes = string.Join("\n", new[] { cur.Notes, item.Notes }.Where(s => s.Length > 0).Distinct()) };
            }
            p.Items.Clear(); foreach (var (k, v) in merged) p.Items[k] = v;
        }
        foreach (var (old, id) in aliases)
        {
            if (Personal.TryGetValue(old, out var pr) && !Personal.ContainsKey(id)) Personal[id] = pr;
            if (Snapshots.TryGetValue(old, out var s) && !Snapshots.ContainsKey(id)) { var c = (JsonObject)s.DeepClone(); c["id"] = id; Snapshots[id] = c; }
        }
        if (lookup != null)
            foreach (var id in Favourites.Concat(Projects.SelectMany(p => p.Items.Keys)).Distinct().ToList()) Remember(lookup(id) ?? null);
        Save();
    }

    // ----- CSV export (same columns as the website) -----

    public string ExportCsv(Project p, Func<string, NormalizedAsset?> lookup)
    {
        var rows = new List<string[]> { new[] { "Project", "Asset name", "Catalogue reference", "Model ID", "Asset type", "Category", "Channels", "Original preview links", "Archive post links", "Archive filenames", "Quantity", "Project status", "Project notes", "Personal review", "Personal notes", "Catalogue state" } };
        foreach (var (id, item) in p.Items)
        {
            var x = lookup(id);
            Snapshots.TryGetValue(id, out var s);
            string S(string k) => s?[k] is JsonValue v && v.TryGetValue<string>(out var t) ? t : "";
            Personal.TryGetValue(id, out var pr);
            rows.Add([
                p.Name, x?.Name ?? (S("name") is { Length: > 0 } n ? n : id), id, x?.ModelId ?? "", x != null ? Taxonomy.TypeLabel(x.Type) : S("assetType"),
                x?.Category ?? S("category"), x != null ? string.Join(" | ", x.Sources.Select(z => z.Channel).Distinct()) : S("channel"),
                x != null ? string.Join(" | ", x.Sources.Select(z => z.PreviewLink).Distinct()) : S("source"),
                x != null ? string.Join(" | ", x.Sources.SelectMany(z => z.ArchiveLinks.Select(a => a.Source)).Distinct()) : "",
                x != null ? string.Join(" | ", x.ArchiveNames) : "", item.Quantity.ToString(), item.Status, item.Notes, pr?.Status ?? "", pr?.Notes ?? "",
                x != null ? "Preview indexed; archive not downloaded" : "Retained reference; absent from current catalogue",
            ]);
        }
        static string Cell(string v) { if (v.Length > 0 && "=+@-".Contains(v[0])) v = "'" + v; return "\"" + v.Replace("\"", "\"\"") + "\""; }
        return "﻿" + string.Join("\r\n", rows.Select(r => string.Join(",", r.Select(Cell))));
    }
}
