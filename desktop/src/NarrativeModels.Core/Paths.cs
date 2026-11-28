namespace NarrativeModels.Core;

/// <summary>
/// Per-user storage under %LOCALAPPDATA%\NarrativeModels. The catalogue, the thumbnail cache and the staff
/// workspace are kept in separate folders so a catalogue update never touches private projects or notes.
/// </summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string Catalogue => Path.Combine(Root, "catalogue");
    public string Thumbnails => Path.Combine(Root, "thumbnails");
    public string Workspace => Path.Combine(Root, "workspace");
    public string Logs => Path.Combine(Root, "logs");
    public string WorkspaceDb => Path.Combine(Workspace, "workspace.db");
    public string SettingsFile => Path.Combine(Workspace, "settings.json");

    public AppPaths(string? root = null)
    {
        Root = root ?? Environment.GetEnvironmentVariable("NARRATIVE_MODELS_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NarrativeModels");
        foreach (var d in new[] { Root, Catalogue, Thumbnails, Workspace, Logs }) Directory.CreateDirectory(d);
    }

    public void Log(string message)
    {
        try { File.AppendAllText(Path.Combine(Logs, "narrative-models.log"), $"{DateTimeOffset.Now:u} {message}{Environment.NewLine}"); }
        catch { /* logging must never break the app */ }
    }
}
