using System.Text.Json;

namespace NarrativeModels.Core;

public sealed class AppSettings
{
    public const string DefaultReleaseUrl = "https://narrative-model-library-trial.yobyob97.chatgpt.site/desktop-release.json";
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

    public static AppSettings Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save(string file)
    {
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, true);
    }
}
