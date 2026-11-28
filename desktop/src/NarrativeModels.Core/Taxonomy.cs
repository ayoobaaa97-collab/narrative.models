using System.Text.RegularExpressions;

namespace NarrativeModels.Core;

/// <summary>Section, type, review and category rules copied from the deployed app.js.</summary>
public static partial class Taxonomy
{
    public sealed record Section(string Id, string Label, string Icon);

    public static readonly IReadOnlyList<Section> Sections =
    [
        new("all", "All assets", "▦"), new("model", "Models", "▱"), new("scene", "Full scenes", "▧"),
        new("material_texture", "Materials & textures", "◒"), new("hdri", "HDRI", "☼"), new("revit", "Revit models", "▤"),
        new("app", "Useful apps", "▣"), new("course", "Courses", "◫"), new("plugin_script", "Plugins & scripts", "⌘"),
        new("unknown", "Unclassified", "◇"),
    ];

    public static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>
    {
        ["model"] = "Individual model", ["collection"] = "Model collection", ["scene"] = "Full scene",
        ["material_texture"] = "Material / Texture", ["hdri"] = "HDRI", ["revit"] = "Revit model", ["app"] = "Useful app",
        ["course"] = "Course", ["plugin_script"] = "Plugin / Script", ["unknown"] = "Unclassified",
    };

    public static readonly IReadOnlyDictionary<string, string> Reviews = new Dictionary<string, string>
    {
        ["reviewed"] = "Reviewed", ["source_classified"] = "Source classified", ["needs_review"] = "Needs review",
    };

    public static readonly IReadOnlyDictionary<string, string> Availability = new Dictionary<string, string>
    {
        ["archive"] = "Archive post linked", ["preview"] = "Preview post only", ["contact"] = "Contact / source inquiry", ["unavailable"] = "Source unavailable",
    };

    static readonly Dictionary<string, string> CategoryAliases = new()
    {
        ["Decor"] = "Decor & Accessories", ["Chairs"] = "Chairs & Stools", ["Storage"] = "Wardrobes & Storage",
        ["Kitchen"] = "Kitchens", ["Bathroom"] = "Bathrooms & Sanitary", ["Appliances"] = "Appliances & Electronics",
        ["Materials"] = "Materials & Textures", ["Environment Maps"] = "HDRI", ["3D Software"] = "Applications",
        ["Training"] = "Courses", ["Courses & Tutorials"] = "Courses", ["Plugins & Add-ons"] = "Plugins & scripts",
        ["Plugins & Scripts"] = "Plugins & scripts", ["Uncategorized"] = "Unclassified",
    };

    public static string CatalogueCategory(string? value) =>
        string.IsNullOrEmpty(value) ? "Unclassified" : CategoryAliases.TryGetValue(value, out var v) ? v : value;

    [GeneratedRegex(@"full.?scene|complete.?scene|^scenes?$")] private static partial Regex SceneRx();

    /// <summary>app.js typeFor(): assetType key, or a keyword match on the type label.</summary>
    public static string TypeFor(string? assetType, string? type, bool collection)
    {
        var key = Text.Norm(assetType).Replace(' ', '_');
        if (Types.ContainsKey(key)) return collection && key == "model" ? "collection" : key;
        var s = Text.Norm(!string.IsNullOrEmpty(assetType) ? assetType : !string.IsNullOrEmpty(type) ? type : "Individual model");
        if (SceneRx().IsMatch(s)) return "scene";
        if (s.Contains("collection")) return "collection";
        if (s.Contains("hdri")) return "hdri";
        if (s.Contains("revit")) return "revit";
        if (Regex.IsMatch(s, "material|texture")) return "material_texture";
        if (Regex.IsMatch(s, "plugin|script")) return "plugin_script";
        if (Regex.IsMatch(s, "course|tutorial")) return "course";
        if (Regex.IsMatch(s, "useful app|software|application|^app$")) return "app";
        if (Regex.IsMatch(s, "unclassified|unknown|unverified")) return "unknown";
        return "model";
    }

    public static string SectionFor(string type) => type == "collection" ? "model" : type;

    public static string SectionLabel(string id) => Sections.FirstOrDefault(s => s.Id == id)?.Label ?? "All assets";
    public static string TypeLabel(string id) => Types.TryGetValue(id, out var v) ? v : "Unclassified";
}
