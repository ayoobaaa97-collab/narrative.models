using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using NarrativeModels.Core;

namespace NarrativeModels.Tests;

public class TextAndTaxonomyTests
{
    [Fact] public void NormalisesAccentsAndHarakat() { Assert.Equal("cafe", Text.Norm("Café")); Assert.Equal("كرسي", Text.Norm("كُرْسِي")); Assert.Equal("a b", Text.Norm("A_ b")); }
    [Fact] public void ExpandsMultilingualAliases() { Assert.Equal(["sofa"], Text.Words("Диван")); Assert.Equal(["chair"], Text.Words("كرسي")); Assert.Contains("stone", Text.IndexedText("Carrara marble")); }
    [Fact] public void BuildsPrefixFtsQuery() => Assert.Equal("\"white\"* AND \"table\"*", Text.FtsQuery("White desk"));
    [Fact] public void RejectsUnsafeImagesAndUrls()
    {
        Assert.Equal("", Text.SafeImage("https://evil.example/a.webp"));
        Assert.Equal("", Text.SafeImage("../secret.webp"));
        Assert.Equal("", Text.SafeUrl("http://t.me/x"));
        Assert.Equal("", Text.SafeUrl("https://user:pw@t.me/x"));
        Assert.Equal("images/a.webp", Text.SafeImage("images/a.webp"));
    }
    [Theory]
    [InlineData("revit", null, false, "revit")]
    [InlineData("model", null, true, "collection")]
    [InlineData("Full scene", null, false, "scene")]
    [InlineData("", "Plugin / Script", false, "plugin_script")]
    [InlineData("Environment HDRI", null, false, "hdri")]
    [InlineData("whatever", null, false, "model")]
    public void TypeRulesMatchWebsite(string assetType, string? type, bool collection, string expected) => Assert.Equal(expected, Taxonomy.TypeFor(assetType, type, collection));
    [Fact] public void CategoryAliases() { Assert.Equal("Chairs & Stools", Taxonomy.CatalogueCategory("Chairs")); Assert.Equal("Unclassified", Taxonomy.CatalogueCategory("")); }
}

public class ReleaseContractTests
{
    [Fact]
    public void ParsesPublishedReleaseInventory()
    {
        var inv = ReleaseInventory.Parse(File.ReadAllBytes(Path.Combine(Fixtures.Dist, "desktop-release.json")));
        Assert.Equal(1, inv.SchemaVersion);
        Assert.Contains(inv.Files, f => f.Path == "shared-library/manifest.json");
        foreach (var f in inv.Files.Take(8)) ReleaseInventory.Verify(f, ReleaseInventory.Decode(File.ReadAllBytes(Path.Combine(Fixtures.Dist, f.Path))));
    }

    [Theory]
    [InlineData("../catalog.json")]
    [InlineData("shared-library/../../x.json")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("shared-library\\index-000.json.gz")]
    [InlineData("secrets.json")]
    public void RejectsUnsafePaths(string path) => Assert.False(ReleaseInventory.IsSafePath(path));

    [Fact]
    public void RejectsTamperedRevisionAndUnsupportedSchema()
    {
        var json = File.ReadAllText(Path.Combine(Fixtures.Dist, "desktop-release.json"));
        var tampered = json.Replace("\"decodedBytes\": 35584", "\"decodedBytes\": 35585");
        Assert.Throws<InvalidDataException>(() => ReleaseInventory.Parse(Encoding.UTF8.GetBytes(tampered)));
        Assert.Throws<UnsupportedSchemaException>(() => ReleaseInventory.Parse(Encoding.UTF8.GetBytes(json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"))));
    }

    [Fact]
    public void DetectsGzipByMagicBytesAndLimitsSize()
    {
        var plain = Encoding.UTF8.GetBytes("{\"a\":1}");
        Assert.Equal(plain, ReleaseInventory.Decode(plain));
        Assert.Equal(plain, ReleaseInventory.Decode(Fixtures.Gz(plain)));
        Assert.Throws<InvalidDataException>(() => ReleaseInventory.Decode(Fixtures.Gz(new byte[5000]), 1000));
    }

    [Fact]
    public void ExpandsRealSharedTupleAndJoinsDetail()
    {
        var manifest = SharedManifest.Parse(ReleaseInventory.Decode(File.ReadAllBytes(Path.Combine(Fixtures.Dist, "shared-library/manifest.json"))));
        var row = ((JsonArray)Fixtures.ReadDist("shared-library/index-021.json.gz")).OfType<JsonArray>().First(r => r[0]!.GetValue<string>() == "1375941084:715");
        var x = AssetNormalizer.ExpandShared(row, manifest);
        Assert.Equal("shared-1375941084-715", x["id"]!.GetValue<string>());
        Assert.Equal("shared-library/details-054.json.gz", x["externalDetail"]!.GetValue<string>());
        var detail = ((JsonArray)Fixtures.ReadDist("shared-library/details-054.json.gz")).OfType<JsonObject>().First(d => d["id"]!.GetValue<string>() == "1375941084:715");
        AssetNormalizer.MergeSharedDetail(x, detail);
        var a = AssetNormalizer.Normalize(x);
        Assert.Equal("plugin_script", a.Section);
        Assert.Equal("Exterior Scene", a.SourceCategory);            // the source's own category is preserved…
        Assert.NotEqual(a.SourceCategory, a.Category);               // …next to the corrected catalogue category
        Assert.Contains("Chaos Corona 11 for 3ds Max 2016 - 2024.rar", a.ArchiveNames);
        Assert.Empty(a.AssociatedArchiveNames);                       // a filename alone is not an archive post
        Assert.Equal("Open source post", AssetNormalizer.PrimaryAction(a).Label);
        Assert.Equal("2016", a.SoftwareVersion);
        Assert.Contains(a.ClassificationEvidence, e => e.Kind == "metadata_correction");
        Assert.StartsWith("https://i7amood1997-arch.github.io/Telegram-library/thumbs/", a.Image);
    }

    [Fact]
    public void RevitOneTaishaKeepsPerAttachmentEvidence()
    {
        var x = ((JsonArray)Fixtures.ReadDist("catalog.json")["models"]!).OfType<JsonObject>().First(m => m["id"]!.ToString() == "web-revitone-2871");
        var a = AssetNormalizer.Normalize(x);
        Assert.Equal("revit", a.Type);
        Assert.Equal("archive", a.Availability);
        var links = a.Sources.Single().ArchiveLinks;
        Assert.Equal(2, links.Count);
        Assert.Equal("https://t.me/RevitOne/2872", links.Single(l => l.Filename.Contains("792790")).Source);
        Assert.Equal("https://t.me/RevitOne/2873", links.Single(l => l.Filename.Contains("832425L")).Source);
        Assert.All(links, l => Assert.False(string.IsNullOrWhiteSpace(l.Evidence)));
        Assert.Equal(2, a.ArchiveNames.Count);
        Assert.Equal("Open archive post", AssetNormalizer.PrimaryAction(a).Label);
    }

    [Fact]
    public void IdentityConflictDisablesVerifiedModelId()
    {
        var conflict = ((JsonArray)Fixtures.ReadDist("catalog.json")["models"]!).OfType<JsonObject>().First(m => m["identityConflict"]?.GetValue<bool>() == true);
        var a = AssetNormalizer.Normalize(conflict);
        Assert.True(a.IdentityConflict);
        Assert.Equal("", a.ModelId);
        Assert.Equal("needs_review", a.Review);
        Assert.NotEmpty(a.ClaimedIds);   // the claims are preserved as evidence
    }
}

public class SyncTests
{
    static CatalogueStore NewStore(out AppPaths paths) { paths = new AppPaths(Fixtures.TempDir("home")); var s = new CatalogueStore(paths); s.Open(); return s; }

    [Fact]
    public async Task MiniReleaseSyncIsVerifiedAndIdempotent()
    {
        var release = Fixtures.MiniRelease(Fixtures.TempDir("rel"));
        var store = NewStore(out _);
        var first = await store.SyncAsync(new FolderReleaseSource(release), null, default);
        Assert.True(first.Changed);
        Assert.Equal(first.Stats.Total, first.Stats.BaseRecords + first.Stats.SharedRecords);
        var again = await store.SyncAsync(new FolderReleaseSource(release), null, default);
        Assert.False(again.Changed);
        Assert.Equal(first.Revision, store.Active!.Revision);
        var (n, page) = await store.SearchAsync(new CatalogueQuery { Text = "TAISHA" }, 0, 10, default);
        Assert.Equal(1, n);
        Assert.Equal("web-revitone-2871", page[0].Key);
        var plugin = await store.SearchAsync(new CatalogueQuery { Section = "plugin_script" }, 0, 50, default);
        Assert.Contains(plugin.Page, c => c.Key == "shared-1375941084-715");
        Assert.DoesNotContain(store.Categories("plugin_script"), f => f.Value == "Sofas");
    }

    [Fact]
    public async Task CorruptShardIsRejectedAndPreviousGenerationKept()
    {
        var good = Fixtures.MiniRelease(Fixtures.TempDir("good"));
        var store = NewStore(out var paths);
        await store.SyncAsync(new FolderReleaseSource(good), null, default);
        var keep = store.Active!.Revision;
        var bad = Fixtures.MiniRelease(Fixtures.TempDir("bad"), 30);
        var index = Path.Combine(bad, "shared-library", "index-000.json.gz");
        var bytes = File.ReadAllBytes(index); bytes[^20] ^= 0xFF; File.WriteAllBytes(index, bytes);   // corrupt after the inventory was written
        await Assert.ThrowsAnyAsync<Exception>(() => store.SyncAsync(new FolderReleaseSource(bad), null, default));
        Assert.Equal(keep, store.Active!.Revision);
        Assert.Empty(Directory.GetDirectories(paths.Catalogue, "staging-*"));
    }

    [Fact]
    public async Task MissingShardIsRejected()
    {
        var rel = Fixtures.MiniRelease(Fixtures.TempDir("missing"));
        File.Delete(Directory.GetFiles(Path.Combine(rel, "shared-library"), "details-*").First());
        var store = NewStore(out var paths);
        await Assert.ThrowsAnyAsync<Exception>(() => store.SyncAsync(new FolderReleaseSource(rel), null, default));
        Assert.Null(store.Active);
        Assert.Empty(Directory.GetDirectories(paths.Catalogue, "staging-*"));
    }

    [Fact]
    public async Task MixedGenerationIsNeverActivated()
    {
        var a = Fixtures.MiniRelease(Fixtures.TempDir("a"), 40);
        var b = Fixtures.MiniRelease(Fixtures.TempDir("b"), 20);
        var store = NewStore(out _);
        await Assert.ThrowsAsync<MixedReleaseException>(() => store.SyncAsync(new ChangingSource(a, b), null, default));
        Assert.Null(store.Active);
    }

    [Fact]
    public async Task DuplicateCatalogueKeysAreRejected()
    {
        var rel = Fixtures.MiniRelease(Fixtures.TempDir("dup"), 10, c =>
        {
            var models = (JsonArray)c["models"]!;
            models.Add(models[0]!.DeepClone());
        });
        var store = NewStore(out _);
        var e = await Assert.ThrowsAnyAsync<Exception>(() => store.SyncAsync(new FolderReleaseSource(rel), null, default));
        Assert.Contains("Duplicate", e.Message);
    }

    [Fact]
    public async Task InterruptedUpgradeAndDamagedGenerationRecover()
    {
        var r1 = Fixtures.MiniRelease(Fixtures.TempDir("r1"), 40);
        var r2 = Fixtures.MiniRelease(Fixtures.TempDir("r2"), 25);
        var store = NewStore(out var paths);
        await store.SyncAsync(new FolderReleaseSource(r1), null, default);
        var older = store.Active!.Revision;
        await store.SyncAsync(new FolderReleaseSource(r2), null, default);
        var newer = store.Active!;
        Directory.CreateDirectory(Path.Combine(paths.Catalogue, "staging-interrupted", "shared-library"));   // an upgrade killed mid-download
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.WriteAllText(Path.Combine(paths.Catalogue, newer.Folder, "catalogue.db"), "damaged");          // and a damaged newest generation
        var reopened = new CatalogueStore(paths);
        Assert.True(reopened.Open());
        Assert.Equal(older, reopened.Active!.Revision);
        Assert.NotNull(reopened.RecoveryNote);
        Assert.Empty(Directory.GetDirectories(paths.Catalogue, "staging-*"));
    }

    [Fact]
    public async Task SnapshotExportImportsOnAnotherPc()
    {
        var rel = Fixtures.MiniRelease(Fixtures.TempDir("snap"));
        var a = NewStore(out _);
        await a.SyncAsync(new FolderReleaseSource(rel), null, default);
        var zip = Path.Combine(Fixtures.TempDir("zip"), "catalogue.zip");
        a.ExportSnapshot(zip);
        var b = NewStore(out _);
        var result = await b.ImportSnapshotAsync(zip, null, default);
        Assert.Equal(a.Active!.Revision, result.Revision);
        Assert.Equal(a.Stats!.Total, b.Stats!.Total);
    }

    sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => f(r);
    }

    [Fact]
    public async Task HttpRejectsRedirectsAndTimesOutSlowShards()
    {
        var redirect = new HttpReleaseSource(new Uri("https://studio.example/desktop-release.json"),
            new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://elsewhere.example/") } })));
        await Assert.ThrowsAsync<InvalidDataException>(() => redirect.GetInventoryAsync(default));

        var slow = new HttpReleaseSource(new Uri("https://studio.example/desktop-release.json"),
            new StubHandler(async r => { await Task.Delay(5000); return new HttpResponseMessage(HttpStatusCode.OK); })) { FileTimeout = TimeSpan.FromMilliseconds(200), Retries = 2 };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow.GetFileAsync("catalog.json", 10, default));

        var missing = new HttpReleaseSource(new Uri("https://studio.example/desktop-release.json"),
            new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        await Assert.ThrowsAsync<FileNotFoundException>(() => missing.GetFileAsync("shared-library/index-000.json.gz", 10, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => missing.GetFileAsync("../etc/passwd", 10, default));
    }
}

public class WorkspaceTests
{
    static WorkspaceStore NewWorkspace() => new(Path.Combine(Fixtures.TempDir("ws"), "workspace.db"));

    const string WebBackup = """
        {"version":2,"exportedAt":"2026-11-20T10:00:00.000Z","favourites":["6135973.65b6ac637b1db","old-ref-1","withdrawn-ref"],
         "projects":[{"id":"project-ni122","name":"NI_122 · Client","items":{"old-ref-1":{"quantity":3,"status":"Approved","notes":"Lobby"},"web-revitone-2871":{"quantity":12,"status":"Weird","notes":""},"withdrawn-ref":{"quantity":0,"status":"Rejected","notes":"keep me"}},"createdAt":"2026-11-01T00:00:00.000Z"}],
         "activeProjectId":"project-ni122","personal":{"old-ref-1":{"status":"Approved","notes":"Use walnut","updatedAt":"x"}},
         "snapshots":{"withdrawn-ref":{"id":"withdrawn-ref","name":"Withdrawn lamp","category":"Lighting"}},"density":"compact"}
        """;

    [Fact]
    public void RestoresWebBackupWithAliasesAndRetainsUnresolvedReferences()
    {
        var ws = NewWorkspace();
        var aliases = new Dictionary<string, string> { ["old-ref-1"] = "6135973.65b6ac637b1db" };
        ws.Restore(JsonNode.Parse(WebBackup), aliases);
        var p = ws.Projects.Single(x => x.Id == "project-ni122");
        Assert.Equal(3, p.Items["6135973.65b6ac637b1db"].Quantity);          // alias migrated
        Assert.Equal("Shortlisted", p.Items["web-revitone-2871"].Status);    // invalid status normalised as on the website
        Assert.Equal(1, p.Items["withdrawn-ref"].Quantity);                  // quantity clamped, reference retained
        Assert.Contains("withdrawn-ref", ws.Favourites);
        Assert.Equal("Use walnut", ws.Personal["6135973.65b6ac637b1db"].Notes);
        Assert.Equal("Withdrawn lamp", ws.Snapshots["withdrawn-ref"]["name"]!.GetValue<string>());

        p.Items["web-revitone-2871"].Notes = "Changed after restore";
        ws.Restore(JsonNode.Parse(WebBackup), aliases);                       // repeated restore is safe
        Assert.Equal("Changed after restore", ws.Projects.Single(x => x.Id == "project-ni122").Items["web-revitone-2871"].Notes);
        Assert.Equal(1, ws.Projects.Count(x => x.Id == "project-ni122"));
    }

    [Fact]
    public void BackupRoundTripsAndPersistsAcrossRestart()
    {
        var path = Path.Combine(Fixtures.TempDir("ws"), "workspace.db");
        var ws = new WorkspaceStore(path);
        ws.ToggleFavourite("a1", null);
        ws.ToggleProjectItem("a1", null);
        ws.UpdateItem("a1", quantity: 4, status: "Approved", notes: "Reception");
        ws.ActiveProject.Status = "On hold"; ws.Save();
        var json = ws.ExportBackup();
        Assert.Equal(2, json["version"]!.GetValue<int>());
        var reopened = new WorkspaceStore(path);
        Assert.Equal(4, reopened.ActiveProject.Items["a1"].Quantity);
        Assert.Equal("On hold", reopened.ActiveProject.Status);
        var other = NewWorkspace();
        other.Restore(JsonNode.Parse(json.ToJsonString()), new Dictionary<string, string>());
        Assert.Equal("Reception", other.Projects.Single(p => p.Id == ws.ActiveProject.Id).Items["a1"].Notes);
    }

    [Fact]
    public void RejectsUnsupportedBackups()
    {
        Assert.Throws<InvalidDataException>(() => NewWorkspace().Restore(JsonNode.Parse("{\"version\":1,\"favourites\":[],\"projects\":[]}"), new Dictionary<string, string>()));
        Assert.Throws<InvalidDataException>(() => NewWorkspace().Restore(JsonNode.Parse("[]"), new Dictionary<string, string>()));
    }

    [Fact]
    public void CsvNeutralisesFormulaCells()
    {
        var ws = NewWorkspace();
        ws.ToggleProjectItem("x", null);
        ws.UpdateItem("x", notes: "=HYPERLINK(\"http://bad\")");
        var csv = ws.ExportCsv(ws.ActiveProject, _ => null);
        Assert.Contains("\"'=HYPERLINK(\"\"http://bad\"\")\"", csv);
        Assert.Contains("Retained reference; absent from current catalogue", csv);
    }
}
