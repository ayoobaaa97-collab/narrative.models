using System.Text.Json;

namespace NarrativeModels.Core;

public sealed class AppSettings
{
    public const string DefaultReleaseUrl = "https://ayoobaaa97-collab.github.io/narrative.models/desktop-release.json";
    public string ReleaseUrl { get; set; } = DefaultReleaseUrl;
    public bool WeeklyCheck { get; set; } = true;
    public DateTimeOffset? LastCheckAttempt { get; set; }
    public DateTimeOffset? LastSuccessfulSync { get; set; }
    public string LastSyncMessage { get; set; } = "";
    public bool CachePreviews { get; set; } = true;
    public int PreviewCacheLimitMb { get; set; } = 1024;

    public bool CheckDue(DateTimeOffset now) => WeeklyCheck && (LastCheckAttempt == null || now - LastCheckAttempt.Value >= TimeSpan.FromDays(7));

    /// <summary>The site folder the release belongs to; site-relative previews (images/…) resolve against it.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Uri SiteBase => new(new Uri(ReleaseUrl), "./");

    /// <summary>Earlier studio defaults; a PC still on one of these (never customised) moves to the current publisher.</summary>
    public static readonly string[] LegacyDefaultUrls = ["https://narrative-model-library-trial.yobyob97.chatgpt.site/desktop-release.json"];

    public static AppSettings Load(string file)
    {
        AppSettings s;
        try { s = File.Exists(file) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new() : new(); }
        catch { s = new(); }
        if (LegacyDefaultUrls.Contains(s.ReleaseUrl, StringComparer.OrdinalIgnoreCase))
        {
            s.ReleaseUrl = DefaultReleaseUrl;
            s.LastCheckAttempt = null;   // new publisher: check at this launch rather than waiting a week
        }
        return s;
    }

    public void Save(string file)
    {
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, true);
    }
}
