using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using NarrativeModels.Core;

namespace NarrativeModels.App;

/// <summary>Shared services for the one staff window.</summary>
public static class Services
{
    public static AppPaths Paths { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = null!;
    public static CatalogueStore Catalogue { get; private set; } = null!;
    public static WorkspaceStore Workspace { get; private set; } = null!;
    public static ThumbnailCache Thumbs { get; private set; } = null!;
    public static string Version => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "1.0.0";
    public static string BuildLabel => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "SigningState")?.Value ?? "Internal build · unsigned";

    public static void Init()
    {
        Paths = new AppPaths();
        Settings = AppSettings.Load(Paths.SettingsFile);
        Catalogue = new CatalogueStore(Paths);
        Workspace = new WorkspaceStore(Paths.WorkspaceDb);
        Thumbs = new ThumbnailCache(Paths.Thumbnails, Settings.SiteBase) { Enabled = Settings.CachePreviews, LimitBytes = Settings.PreviewCacheLimitMb * 1024L * 1024 };
    }

    public static void SaveSettings() => Settings.Save(Paths.SettingsFile);

    /// <summary>Open an HTTPS source link in the system browser. Untrusted captions never become links.</summary>
    public static void OpenUrl(string? url)
    {
        var safe = Text.SafeUrl(url);
        if (safe.Length == 0) { MessageBox.Show("This link is not an HTTPS source link and was not opened.", "narrative.models"); return; }
        Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
    }

    public static void OpenFolder(string path)
    {
        if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
    }
}

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        try { Services.Init(); }
        catch (Exception ex)
        {
            MessageBox.Show("narrative.models could not open its local data folder.\n\n" + ex.Message, "narrative.models", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Services.Paths?.Log("Unhandled: " + e.Exception);
        MessageBox.Show("Something went wrong: " + e.Exception.Message + "\n\nYour workspace is saved. Details were written to the log.", "narrative.models", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
