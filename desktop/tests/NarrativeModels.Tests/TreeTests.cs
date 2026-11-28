using Microsoft.Data.Sqlite;
using NarrativeModels.Core;

namespace NarrativeModels.Tests;

public class TreeTests
{
    [Fact]
    public async Task CategoryTreeIsImportedFilterableAndCarriesEvidence()
    {
        var rel = Fixtures.MiniRelease(Fixtures.TempDir("tree"));
        var store = new CatalogueStore(new AppPaths(Fixtures.TempDir("home")));
        store.Open();
        await store.SyncAsync(new FolderReleaseSource(rel), null, default);
        var taisha = store.GetAsset("web-revitone-2871")!;
        Assert.Equal("Revit families", taisha.TreeGroup);
        Assert.Equal("Lighting", taisha.TreeSub);
        Assert.Contains("pendant", taisha.TreeEvidence, StringComparison.OrdinalIgnoreCase);
        var plugin = store.GetAsset("shared-1375941084-715")!;           // shared tuple fields 14/15
        Assert.Equal("Plugins & scripts", plugin.TreeGroup);
        Assert.NotEqual("", plugin.TreeEvidence);
        var (n, page) = await store.SearchAsync(new CatalogueQuery { Tree = "s:Revit families › Lighting" }, 0, 20, default);
        Assert.Contains(page, c => c.Key == "web-revitone-2871");
        Assert.All(page, c => Assert.Equal("Lighting", c.TreeSub));
        var group = await store.SearchAsync(new CatalogueQuery { Section = "plugin_script", Tree = "g:Plugins & scripts" }, 0, 200, default);
        Assert.Equal((await store.SearchAsync(new CatalogueQuery { Section = "plugin_script" }, 0, 1, default)).Total, group.Total);
        var tree = store.Tree("all");
        Assert.Contains(tree, t => t.Group == "Revit families" && t.Subs.Any(s => s.Sub == "Lighting"));
        Assert.Equal(store.Stats!.Total, tree.Sum(t => t.Count));
    }

    [Fact]
    public async Task OlderLocalCatalogueIsRebuiltOfflineFromItsOwnFiles()
    {
        var rel = Fixtures.MiniRelease(Fixtures.TempDir("old"));
        var paths = new AppPaths(Fixtures.TempDir("home"));
        var store = new CatalogueStore(paths);
        store.Open();
        await store.SyncAsync(new FolderReleaseSource(rel), null, default);
        var revision = store.Active!.Revision;
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection("Data Source=" + Path.Combine(paths.Catalogue, store.Active.Folder, "catalogue.db") + ";Pooling=False"))
        { c.Open(); new SqliteCommand("UPDATE meta SET value='1' WHERE key='schema'", c).ExecuteNonQuery(); }   // as written by app 1.0.0
        Directory.Delete(rel, true);                                                                          // and no network/source available
        var reopened = new CatalogueStore(paths);
        Assert.False(reopened.Open());
        Assert.NotNull(reopened.LocalRebuildSource);
        var result = await reopened.SyncAsync(new FolderReleaseSource(reopened.LocalRebuildSource!), null, default);
        Assert.Equal(revision, result.Revision);
        Assert.Equal("Revit families", reopened.GetAsset("web-revitone-2871")!.TreeGroup);
    }

    [Theory]
    [InlineData("compact", "medium")]
    [InlineData("comfortable", "large")]
    [InlineData("small", "small")]
    [InlineData("large", "large")]
    [InlineData(null, "medium")]
    public void CardSizesMapOldDensityValues(string? stored, string expected) => Assert.Equal(expected, WorkspaceStore.NormaliseDensity(stored));
}

public class SettingsTests
{
    [Fact]
    public void LegacyDefaultReleaseUrlMovesToCurrentPublisherButCustomUrlIsKept()
    {
        var dir = Fixtures.TempDir("settings");
        var legacy = Path.Combine(dir, "a.json");
        File.WriteAllText(legacy, "{\"ReleaseUrl\":\"https://narrative-model-library-trial.yobyob97.chatgpt.site/desktop-release.json\",\"LastCheckAttempt\":\"2026-11-28T10:00:00+03:00\"}");
        var migrated = AppSettings.Load(legacy);
        Assert.Equal(AppSettings.DefaultReleaseUrl, migrated.ReleaseUrl);
        Assert.True(migrated.CheckDue(DateTimeOffset.Parse("2026-11-28T11:00:00+03:00")));   // checks the new publisher at once
        var custom = Path.Combine(dir, "b.json");
        File.WriteAllText(custom, "{\"ReleaseUrl\":\"https://studio.example/desktop-release.json\"}");
        Assert.Equal("https://studio.example/desktop-release.json", AppSettings.Load(custom).ReleaseUrl);
    }
}
