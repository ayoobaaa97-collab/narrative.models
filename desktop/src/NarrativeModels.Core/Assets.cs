using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NarrativeModels.Core;

public sealed record ArchiveLink(string Filename, string Source, string Evidence);

public sealed record SourceRef(
    string Key, string ChannelId, string Channel, string Kind, string Source, string PreviewLink, string Image,
    string ImageSha256, string ContactLink, string LinkStatus, string Date, IReadOnlyList<ArchiveLink> ArchiveLinks);

public sealed record SourceAction(string Url, string Label);

public sealed record Evidence(string Kind, string Text);

/// <summary>A catalogue record after applying the deployed normalizeAsset()/sourcesFor() rules.</summary>
public sealed class NormalizedAsset
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Type { get; init; }
    public required string Section { get; init; }
    public required string Category { get; init; }
    public string SourceCategory { get; init; } = "";
    public string Subcategory { get; init; } = "";
    public required string Review { get; init; }
    public required string Renderer { get; init; }
    public required string Availability { get; init; }
    public string Date { get; init; } = "";
    public string Image { get; init; } = "";
    public bool Shared { get; init; }
    public bool IdentityConflict { get; init; }
    public string IdentityConflictReason { get; init; } = "";
    public string ModelId { get; init; } = "";
    public IReadOnlyList<string> ClaimedIds { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> Rooms { get; init; } = [];
    public IReadOnlyList<SourceRef> Sources { get; init; } = [];
    public IReadOnlyList<string> ArchiveNames { get; init; } = [];
    public IReadOnlyList<string> AssociatedArchiveNames { get; init; } = [];
    public IReadOnlyList<Evidence> ClassificationEvidence { get; init; } = [];
    public IReadOnlyList<string> LegacyIds { get; init; } = [];
    public string Caption { get; init; } = "";
    public string ClassificationConfidence { get; init; } = "";
    public string ClassificationReason { get; init; } = "";
    public string DownloadStatus { get; init; } = "";
    public string SoftwareVersion { get; init; } = "";
    public IReadOnlyList<(string Label, string Value)> SoftwareRows { get; init; } = [];
    public int DetailShard { get; init; } = -1;
    /// <summary>Category tree v2 placement (group › subcategory) with its recorded rule evidence.</summary>
    public string TreeGroup { get; init; } = "Unclassified";
    public string TreeSub { get; init; } = "Needs review";
    public string TreeEvidence { get; init; } = "";
    public string TreePath => TreeGroup + " › " + TreeSub;
    public required string SearchText { get; init; }
    public IEnumerable<string> ChannelKeys => Sources.Select(s => s.Key).Distinct();
    public SourceRef? PrimarySource(string? channelKey = null) => Sources.FirstOrDefault(s => s.Key == channelKey) ?? Sources.FirstOrDefault();
}

public static partial class AssetNormalizer
{
    static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    static string Scalar(JsonNode? n)
    {
        if (n is not JsonValue v) return "";
        if (v.TryGetValue<string>(out var s)) return s;
        if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (v.TryGetValue<double>(out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return "";
    }
    static bool True(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    static IEnumerable<JsonNode?> Arr(JsonNode? n) => n as JsonArray ?? [];
    static List<string> Strings(JsonNode? n) => Arr(n).Select(Str).Where(s => s.Length > 0).ToList();
    static List<string> Uniq(IEnumerable<string> a) => a.Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();

    [GeneratedRegex(@"^\d{5,10}$")] private static partial Regex NumericId();
    [GeneratedRegex(@"^\d{5,10}\.[a-f0-9]{8,20}$", RegexOptions.IgnoreCase)] private static partial Regex HexId();
    [GeneratedRegex(@"\s*\|\s*")] private static partial Regex Pipe();
    [GeneratedRegex(@"inquiry|contact", RegexOptions.IgnoreCase)] private static partial Regex Inquiry();
    [GeneratedRegex(@"^shared-library/details-(\d+)\.json\.gz$")] private static partial Regex DetailRef();

    public static List<SourceRef> SourcesFor(JsonObject x)
    {
        var list = new List<SourceRef>();
        var xChannel = Str(x["channel"]);
        foreach (var node in Arr(x["sources"]))
        {
            if (node is not JsonObject s) continue;
            var source = Text.SafeUrl(FirstNonEmpty(Str(s["source"]), Str(s["previewLink"]), Str(s["url"])));
            if (source.Length == 0) continue;
            var archives = Arr(s["archiveLinks"]).OfType<JsonObject>()
                .Select(a => new ArchiveLink(Str(a["filename"]), Text.SafeUrl(Str(a["source"])), Str(a["associationEvidence"])))
                .Where(a => a.Source.Length > 0).ToList();
            var channelId = Scalar(s["channelId"]);
            var channel = FirstNonEmpty(Str(s["channel"]), xChannel, "Unknown channel");
            list.Add(new SourceRef(channelId.Length > 0 ? "id:" + channelId : "name:" + channel, channelId, channel, Str(s["kind"]), source,
                Text.SafeUrl(FirstNonEmpty(Str(s["previewLink"]), Str(s["source"]), Str(s["url"]))), Text.SafeImage(Str(s["image"])),
                Str(s["imageSha256"]), Text.SafeUrl(FirstNonEmpty(Str(s["contactLink"]), Str(s["contactUrl"]))), Str(s["linkStatus"]),
                Str(s["date"]), archives));
        }
        var xs = Text.SafeUrl(Str(x["source"]));
        if (xs.Length > 0 && !list.Any(s => s.Source == xs))
        {
            var channelId = Scalar(x["channelId"]);
            var channel = FirstNonEmpty(xChannel, "Unknown channel");
            list.Insert(0, new SourceRef(channelId.Length > 0 ? "id:" + channelId : "name:" + channel, channelId, channel,
                True(x["externalSnapshot"]) ? "shared_snapshot" : "", xs, xs, Text.SafeImage(Str(x["image"])), "", "", "", Str(x["date"]), []));
        }
        return list;
    }

    static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";

    public static string ActualModelId(JsonObject x)
    {
        if (True(x["identityConflict"])) return "";
        if (True(x["sourceModelIdsVerified"]))
        {
            var n = Arr(x["sourceModelIds"]).Select(Scalar).FirstOrDefault(id => NumericId().IsMatch(id));
            if (n != null) return n;
        }
        if (Str(x["modelIdStatus"]) == "missing") return "";
        return Strings(x["modelIds"]).Append(Scalar(x["id"])).FirstOrDefault(id => HexId().IsMatch(id)) ?? "";
    }

    public static NormalizedAsset Normalize(JsonObject x)
    {
        var key = Scalar(x["id"]);
        var assetType = Str(x["assetType"]);
        var type = Taxonomy.TypeFor(assetType, Str(x["type"]), True(x["collection"]));
        var taxonomy = x["taxonomy"] as JsonObject;
        var category = Taxonomy.CatalogueCategory(FirstNonEmpty(Str(taxonomy?["category"]), Str(x["category"])));
        var sub = Str(taxonomy?["subcategory"]);
        var roomNode = x["room"] ?? x["rooms"];
        var rooms = Uniq(roomNode is JsonValue ? [Str(roomNode)] : Strings(roomNode));
        var reviewStatus = Str(x["reviewStatus"]);
        var conflict = True(x["identityConflict"]);
        var review = conflict ? "needs_review" : Taxonomy.Reviews.ContainsKey(reviewStatus) ? reviewStatus : "needs_review";
        var renderer = FirstNonEmpty(Str(x["renderer"]), "Not specified");
        var sources = SourcesFor(x);
        var downloadStatus = Str(x["downloadStatus"]);
        var availability = sources.Any(s => s.ArchiveLinks.Count > 0) ? "archive"
            : sources.Any(s => s.ContactLink.Length > 0 || s.Kind == "contact") || Inquiry().IsMatch(downloadStatus) ? "contact"
            : sources.Count > 0 ? "preview" : "unavailable";
        var archivesNode = x["archives"];
        var archiveField = archivesNode is JsonValue ? Pipe().Split(Str(archivesNode)).ToList() : Strings(archivesNode);
        var associated = Uniq(sources.SelectMany(s => s.ArchiveLinks.Select(a => a.Filename)));
        var archiveNames = Uniq(archiveField.Concat(associated));
        var tags = Strings(x["tags"]);
        var modelIds = Strings(x["modelIds"]);
        var verifiedSourceIds = True(x["sourceModelIdsVerified"]) ? Arr(x["sourceModelIds"]).Select(Scalar).ToList() : [];
        var claimed = Uniq(modelIds.Concat(Arr(x["claimedModelIds"]).Select(Scalar)).Concat(Arr(x["sourceModelIds"]).Select(Scalar)));
        var caption = Str(x["caption"]);
        var name = FirstNonEmpty(Str(x["name"]), "Unnamed source asset");
        var tree = x["tree"] as JsonObject;
        var treeGroup = FirstNonEmpty(Str(tree?["group"]), "Unclassified");
        var treeSub = FirstNonEmpty(Str(tree?["sub"]), "Needs review");
        var search = Text.IndexedText(string.Join(' ', new[] { name, key, treeGroup, treeSub }.Concat(modelIds).Concat(verifiedSourceIds)
            .Concat([category, Str(x["category"]), sub, Taxonomy.TypeLabel(type)]).Concat(tags).Concat(rooms)
            .Concat([renderer, caption, Str(x["searchText"]), string.Join(" | ", archiveNames)]).Concat(sources.Select(s => s.Channel))));
        var evidence = Arr(x["classificationEvidence"]).OfType<JsonObject>().Select(e => new Evidence(Str(e["kind"]), Str(e["text"]))).ToList();
        var stated = True(x["metadataSourceStated"]);
        var softwareRows = stated
            ? new[] { ("Software", "software"), ("Software version", "softwareVersion"), ("Tool version", "toolVersion"), ("Compatibility", "compatibility") }
                .Select(p => (p.Item1, x[p.Item2] is JsonArray a ? string.Join(", ", a.Select(Str).Where(s => s.Length > 0)) : Str(x[p.Item2])))
                .Where(p => p.Item2.Trim().Length > 0).ToList()
            : [];
        var detailMatch = DetailRef().Match(Str(x["externalDetail"]));
        return new NormalizedAsset
        {
            Key = key, Name = name, Type = type, Section = Taxonomy.SectionFor(type), Category = category,
            SourceCategory = Str(x["sourceCategory"]), Subcategory = sub, Review = review, Renderer = renderer, Availability = availability,
            Date = Str(x["date"]), Image = Text.SafeImage(Str(x["image"])), Shared = True(x["externalSnapshot"]),
            IdentityConflict = conflict, IdentityConflictReason = Str(x["identityConflictReason"]), ModelId = ActualModelId(x),
            ClaimedIds = claimed, Tags = tags, Rooms = rooms, Sources = sources, ArchiveNames = archiveNames, AssociatedArchiveNames = associated,
            ClassificationEvidence = evidence, LegacyIds = Uniq(Arr(x["legacyIds"]).Concat(Arr(x["aliases"]))
                .Select(a => a is JsonObject o ? Scalar(o["id"]) : Scalar(a))),
            Caption = caption, ClassificationConfidence = FirstNonEmpty(Str(x["classificationConfidence"]), Str(x["classificationconfidence"])),
            ClassificationReason = Str(x["classificationReason"]), DownloadStatus = downloadStatus, SoftwareVersion = Str(x["softwareVersion"]),
            SoftwareRows = softwareRows, DetailShard = detailMatch.Success ? int.Parse(detailMatch.Groups[1].Value) : -1, SearchText = search,
            TreeGroup = treeGroup, TreeSub = treeSub, TreeEvidence = Str(tree?["evidence"]),
        };
    }

    /// <summary>The primary card action, following app.js sourceAction().</summary>
    public static SourceAction PrimaryAction(NormalizedAsset x, string? channelKey = null)
    {
        var s = x.PrimarySource(channelKey);
        if (s == null) return new("", "Source unavailable");
        if (x.Shared) return new(s.Source, "Open source post");
        if (s.ArchiveLinks.Count > 0) return new(s.ArchiveLinks[0].Source, "Open archive post");
        if (s.ContactLink.Length > 0) return new(s.ContactLink, "Open contact link");
        return new(s.Source, x.Availability == "contact" ? "Open inquiry source" : s.Kind == "resource" ? "Open resource link" : "View preview post");
    }

    public static string PreviewLabel(NormalizedAsset x, SourceRef s) =>
        x.Availability == "contact" ? "Open inquiry source" : s.Kind == "shared_snapshot" ? "View original source post"
        : s.Kind == "resource" ? "View resource post" : "View preview post";

    public static string EvidenceLabel(string code) => code switch
    {
        "matching_explicit_model_id" => "the archive caption or filename carries the same explicit model ID",
        "explicit_archive_hyperlink" => "the preview post links directly to this archive post",
        "exact_unique_title_match" => "exact unique title / filename match",
        "scoped_numeric_id" => "the same channel-scoped numeric ID appears in the archive",
        _ => code.Replace('_', ' '),
    };

    /// <summary>
    /// app.js expandShared() for the tuple-v1 index: external ID, title, type index, category index, channel index,
    /// source URL, thumbnail basename, Unix time, renderer index, tags, claimed IDs, detail shard, search text and an
    /// optional classification-correction reason. Extra trailing fields are preserved under "extraFields".
    /// </summary>
    public static JsonObject ExpandShared(JsonArray row, SharedManifest m)
    {
        if (row.Count < 13) throw new InvalidDataException("Shared index row has " + row.Count + " fields; tuple-v1 needs at least 13.");
        var externalId = Str(row[0]);
        if (externalId.Length == 0) throw new InvalidDataException("Shared index row lacks an external ID.");
        int Index(int i) => row[i] is JsonValue v && v.TryGetValue<int>(out var n) ? n : throw new InvalidDataException($"Field {i} of {externalId} is not an index.");
        var ch = m.Channels[Index(4)];
        var thumb = Str(row[6]);
        var detail = Index(11);
        var o = new JsonObject
        {
            ["id"] = SharedKey(externalId),
            ["externalId"] = externalId,
            ["name"] = Str(row[1]),
            ["assetType"] = m.Types[Index(2)],
            ["category"] = m.Categories[Index(3)],
            ["channel"] = ch.Title,
            ["channelId"] = ch.Id,
            ["source"] = Str(row[5]),
            ["image"] = thumb.Length > 0 ? m.Origin + "thumbs/" + Uri.EscapeDataString(thumb) : "",
            ["date"] = row[7] is JsonValue ev && ev.TryGetValue<long>(out var epoch) ? DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") : "",
            ["renderer"] = m.Renderers[Index(8)],
            ["tags"] = row[9]?.DeepClone() ?? new JsonArray(),
            ["modelIds"] = row[10]?.DeepClone() ?? new JsonArray(),
            ["reviewStatus"] = "source_classified",
            ["externalSnapshot"] = true,
            ["externalDetail"] = "shared-library/details-" + detail.ToString("000") + ".json.gz",
            ["searchText"] = Str(row[12]),
        };
        if (row.Count > 13 && Str(row[13]).Length > 0) o["classificationReason"] = Str(row[13]);
        // Append-only field 14/15: category tree node and its evidence (dictionaries.tree / dictionaries.treeEvidence).
        if (row.Count > 14 && row[14] is JsonValue tv && tv.TryGetValue<int>(out var node) && node >= 0 && node < m.Tree.Count)
        {
            var treeEv = row.Count > 15 && row[15] is JsonValue evv && evv.TryGetValue<int>(out var ei) && ei >= 0 && ei < m.TreeEvidence.Count ? m.TreeEvidence[ei] : "";
            o["tree"] = new JsonObject { ["group"] = m.Tree[node].Group, ["sub"] = m.Tree[node].Sub, ["evidence"] = treeEv };
        }
        if (row.Count > 16) o["extraFields"] = new JsonArray(row.Skip(16).Select(n => n?.DeepClone()).ToArray());
        return o;
    }

    /// <summary>'shared-' + externalId with the first ':' replaced by '-', as JavaScript String.replace does.</summary>
    public static string SharedKey(string externalId)
    {
        var i = externalId.IndexOf(':');
        return "shared-" + (i < 0 ? externalId : externalId[..i] + "-" + externalId[(i + 1)..]);
    }

    /// <summary>app.js loadSharedDetails(): join caption, archive filenames, version and evidence; keep the source category c.</summary>
    public static void MergeSharedDetail(JsonObject x, JsonObject raw)
    {
        x["caption"] = Str(raw["cap"]);
        var files = Arr(raw["f"]).OfType<JsonArray>().Select(f => f.Count > 0 ? Str(f[0]) : "").Where(s => s.Length > 0).ToList();
        x["archives"] = string.Join(" | ", files);
        x["archiveSizes"] = new JsonArray(Arr(raw["f"]).OfType<JsonArray>().Select(f => (JsonNode?)(f.Count > 1 ? f[1]?.DeepClone() : null)).ToArray());
        x["softwareVersion"] = raw["mv"] is null ? "" : Scalar(raw["mv"]);
        x["sourceCategory"] = Str(raw["c"]);
        x["sourceGroup"] = Str(raw["g"]);
        x["sourceStyle"] = Str(raw["s"]);
        var evidence = new JsonArray
        {
            new JsonObject { ["kind"] = "shared_snapshot", ["text"] = "Original source category: " + FirstNonEmpty(Str(raw["c"]), "Unspecified") + ". Source metadata supplies the title and renderer." },
        };
        var reason = Str(x["classificationReason"]);
        if (reason.Length > 0) evidence.Add(new JsonObject { ["kind"] = "metadata_correction", ["text"] = reason });
        evidence.Add(new JsonObject { ["kind"] = "review_scope", ["text"] = "This shared preview has not been individually visually reviewed." });
        x["classificationEvidence"] = evidence;
    }
}

public sealed record SharedChannel(string Id, string Title);

public sealed class SharedManifest
{
    public required string Origin { get; init; }
    public required int SchemaVersion { get; init; }
    public required string IndexEncoding { get; init; }
    public required IReadOnlyList<string> Types { get; init; }
    public required IReadOnlyList<string> Categories { get; init; }
    public required IReadOnlyList<string> Renderers { get; init; }
    public required IReadOnlyList<SharedChannel> Channels { get; init; }
    public required IReadOnlyList<string> IndexFiles { get; init; }
    public required IReadOnlyList<string> DetailFiles { get; init; }
    public int ImportedRecords { get; init; }
    public int QuarantinedRecords { get; init; }
    public int TotalCatalogueRecords { get; init; }
    public IReadOnlyList<(string Group, string Sub)> Tree { get; init; } = [];
    public IReadOnlyList<string> TreeEvidence { get; init; } = [];
    public IReadOnlyList<string> TreeGroupOrder { get; init; } = [];

    static readonly Regex ShardName = new(@"^(index|details)-\d{3}\.json\.gz$");

    public static SharedManifest Parse(byte[] json)
    {
        var n = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Shared manifest is not a JSON object.");
        var schema = n["schemaVersion"]?.GetValue<int>() ?? 0;
        var encoding = n["indexEncoding"]?.GetValue<string>() ?? "";
        if (schema != 1 || encoding != "tuple-v1")
            throw new UnsupportedSchemaException($"Shared library schema {schema} / {encoding} is not supported by this version of narrative.models. Install the latest staff app.");
        var d = n["dictionaries"] as JsonObject ?? throw new InvalidDataException("Shared manifest has no dictionaries.");
        List<string> L(string k) => (d[k] as JsonArray ?? throw new InvalidDataException("Missing dictionary " + k)).Select(v => v?.GetValue<string>() ?? "").ToList();
        List<string> Files(string k)
        {
            var list = (n[k] as JsonArray ?? []).Select(v => v?.GetValue<string>() ?? "").ToList();
            foreach (var f in list) if (!ShardName.IsMatch(f)) throw new InvalidDataException("Unexpected shard name " + f);
            return list;
        }
        var origin = n["origin"]?.GetValue<string>() ?? "";
        if (Text.SafeUrl(origin) != origin || !origin.EndsWith('/')) throw new InvalidDataException("Shared manifest origin is not a safe HTTPS folder URL.");
        return new SharedManifest
        {
            Origin = origin, SchemaVersion = schema, IndexEncoding = encoding,
            Types = L("types"), Categories = L("categories"), Renderers = L("renderers"),
            Channels = (d["channels"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(c => new SharedChannel(c["id"]?.ToString() ?? "", c["title"]?.GetValue<string>() ?? "Unknown channel")).ToList(),
            IndexFiles = Files("indexFiles"), DetailFiles = Files("detailFiles"),
            Tree = (d["tree"] as JsonArray ?? []).OfType<JsonArray>().Select(t => (t[0]?.GetValue<string>() ?? "Unclassified", t[1]?.GetValue<string>() ?? "Needs review")).ToList(),
            TreeEvidence = (d["treeEvidence"] as JsonArray ?? []).Select(v => v?.GetValue<string>() ?? "").ToList(),
            TreeGroupOrder = (n["treeOrder"] as JsonArray ?? []).OfType<JsonObject>().Select(t => t["group"]?.GetValue<string>() ?? "").ToList(),
            ImportedRecords = n["importedRecords"]?.GetValue<int>() ?? 0,
            QuarantinedRecords = n["quarantinedRecords"]?.GetValue<int>() ?? 0,
            TotalCatalogueRecords = n["totalCatalogueRecords"]?.GetValue<int>() ?? 0,
        };
    }
}

public sealed class UnsupportedSchemaException(string message) : Exception(message);
