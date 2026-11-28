using System.Windows;
using NarrativeModels.Core;

namespace NarrativeModels.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        var s = Services.Settings;
        AboutLine.Text = $"narrative.models for Windows · version {Services.Version} · {Services.BuildLabel} · Narrative Design Studio, Bahrain";
        ReleaseUrl.Text = s.ReleaseUrl;
        WeeklyCheck.IsChecked = s.WeeklyCheck;
        CachePreviews.IsChecked = s.CachePreviews;
        CacheLimit.Text = s.PreviewCacheLimitMb.ToString();
        Info();
    }

    void Info()
    {
        var s = Services.Settings;
        var a = Services.Catalogue.Active;
        SyncInfo.Text = (a != null ? $"Installed release {a.Revision[..12]} (activated {a.ActivatedAt.ToLocalTime():d MMM yyyy HH:mm}), {Services.Catalogue.Stats?.Total:N0} entries.\n" : "No catalogue installed yet.\n")
            + $"Last successful sync: {(s.LastSuccessfulSync?.ToLocalTime().ToString("d MMM yyyy HH:mm") ?? "never")} · last check: {(s.LastCheckAttempt?.ToLocalTime().ToString("d MMM yyyy HH:mm") ?? "never")}\n"
            + (s.LastSyncMessage.Length > 0 ? s.LastSyncMessage : "");
        CacheSize.Text = $"{Services.Thumbs.SizeBytes() / 1048576.0:F0} MB used";
        var p = Services.Paths;
        DataPaths.Text = $"Catalogue  {p.Catalogue}\nPreviews   {p.Thumbnails}\nWorkspace  {p.Workspace}";
    }

    bool Apply()
    {
        var url = ReleaseUrl.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !(u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback)) || !u.AbsolutePath.EndsWith("/desktop-release.json"))
        { Status.Text = "The release URL must be an HTTPS address ending in /desktop-release.json."; return false; }
        var s = Services.Settings;
        s.ReleaseUrl = u.AbsoluteUri;
        s.WeeklyCheck = WeeklyCheck.IsChecked == true;
        s.CachePreviews = CachePreviews.IsChecked == true;
        s.PreviewCacheLimitMb = int.TryParse(CacheLimit.Text, out var mb) ? Math.Clamp(mb, 50, 20000) : 1024;
        Services.Thumbs.Enabled = s.CachePreviews;
        Services.Thumbs.LimitBytes = s.PreviewCacheLimitMb * 1024L * 1024;
        Services.Thumbs.SiteBase = s.SiteBase;
        Services.SaveSettings();
        return true;
    }

    void OnSave(object sender, RoutedEventArgs e) { if (Apply()) { Services.Thumbs.Prune(); Status.Text = "Settings saved."; Info(); } }
    void OnReset(object sender, RoutedEventArgs e) => ReleaseUrl.Text = AppSettings.DefaultReleaseUrl;

    async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (!Apply() || Owner is not MainWindow main) return;
        Status.Text = "Checking the published catalogue…";
        await main.RefreshFromSettings();
        Status.Text = Services.Settings.LastSyncMessage;
        Info();
    }

    void OnClearCache(object sender, RoutedEventArgs e)
    {
        var old = Services.Thumbs.LimitBytes;
        Services.Thumbs.LimitBytes = 0;
        var (n, _) = Services.Thumbs.Prune();
        Services.Thumbs.LimitBytes = old;
        Status.Text = $"{n} cached previews removed.";
        Info();
    }

    void OnOpenData(object sender, RoutedEventArgs e) => Services.OpenFolder(Services.Paths.Root);
}
