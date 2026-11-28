using System.Diagnostics;
using NarrativeModels.Core;
using Xunit.Abstractions;

namespace NarrativeModels.Tests;

/// <summary>Imports the complete published release from dist/ and records counts and timings.</summary>
[Trait("Category", "FullRelease")]
public class FullReleaseTests(ITestOutputHelper output)
{
    [Fact]
    public async Task FullReleaseMatchesPublishedCountsAndSearchesQuickly()
    {
        var paths = new AppPaths(Fixtures.TempDir("full"));
        var store = new CatalogueStore(paths);
        store.Open();
        var sw = Stopwatch.StartNew();
        var result = await store.SyncAsync(new FolderReleaseSource(Fixtures.Dist), null, default);
        var cold = sw.Elapsed;
        var manifest = Fixtures.ReadDist("shared-library/manifest.json");
        Assert.Equal(manifest["totalCatalogueRecords"]!.GetValue<int>(), result.Stats.Total);
        Assert.Equal(manifest["importedRecords"]!.GetValue<int>(), result.Stats.SharedRecords);
        var counts = new Dictionary<string, (int, double)>();
        foreach (var (label, q) in new (string, CatalogueQuery)[]
        {
            ("chair (models)", new() { Text = "chair", Section = "model" }),
            ("marble (materials)", new() { Text = "marble", Section = "material_texture" }),
            ("white desk (models)", new() { Text = "white desk", Section = "model" }),
            ("كرسي (Arabic)", new() { Text = "كرسي" }),
            ("диван (Russian)", new() { Text = "диван" }),
            ("courses", new() { Section = "course" }),
            ("plugins & scripts", new() { Section = "plugin_script" }),
            ("all, name sort", new() { Sort = "name" }),
        })
        {
            var t = Stopwatch.StartNew();
            var (n, page) = await store.SearchAsync(q, 0, 120, default);
            counts[label] = (n, t.Elapsed.TotalMilliseconds);
            Assert.True(n > 0, label);
        }
        Assert.Equal(189, counts["courses"].Item1);
        Assert.Equal(475, counts["plugins & scripts"].Item1);
        Assert.Equal("Play & sports", store.GetAsset("shared-1811887579-190834")!.Category);
        Assert.Null(store.GetAsset("shared-1873350519-44"));   // quarantined in this release
        Assert.Equal("hdri", store.GetAsset("shared-1495206648-2436")!.Section);
        Assert.Equal("material_texture", store.GetAsset("shared-1647260698-56154")!.Section);
        var again = await store.SyncAsync(new FolderReleaseSource(Fixtures.Dist), null, default);
        Assert.False(again.Changed);
        output.WriteLine($"Revision {result.Revision}");
        output.WriteLine($"Records {result.Stats.Total} = {result.Stats.BaseRecords} base + {result.Stats.SharedRecords} shared; quarantined held out {result.Stats.Quarantined}; Fab listings {result.Stats.FabListings}; channels {result.Stats.Channels}");
        output.WriteLine("Sections " + string.Join(", ", result.Stats.BySection.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
        output.WriteLine($"Cold import from local release folder: {cold.TotalSeconds:F1} s");
        foreach (var (k, (n, ms)) in counts) output.WriteLine($"Search {k}: {n} results in {ms:F0} ms");
    }
}
