using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Microsoft.Win32;

namespace NarrativeModels.App;

public partial class BackupWindow : Window
{
    public BackupWindow()
    {
        InitializeComponent();
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }

    void OnExport(object s, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "Workspace backup (*.json)|*.json", FileName = "Narrative_Workspace_Backup_" + DateTime.Now.ToString("yyyy-MM-dd") + ".json" };
        if (dlg.ShowDialog(this) != true) return;
        File.WriteAllText(dlg.FileName, Services.Workspace.ExportBackup().ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        Status.Text = "Workspace backup saved to " + dlg.FileName;
    }

    void OnRestore(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Workspace backup (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dlg.FileName).Length > 20 * 1024 * 1024) throw new InvalidDataException("Backup exceeds the supported 20 MB.");
            var aliases = Services.Catalogue.Active != null ? Services.Catalogue.Aliases() : new Dictionary<string, string>();
            Status.Text = Services.Workspace.Restore(JsonNode.Parse(File.ReadAllText(dlg.FileName)), aliases,
                id => Services.Catalogue.Active != null ? Services.Catalogue.GetAsset(id) : null);
        }
        catch (Exception ex) { Status.Text = ex is JsonException ? "Backup could not be read." : ex.Message; }
    }

    void OnExportSnapshot(object s, RoutedEventArgs e)
    {
        if (Services.Catalogue.Active == null) { Status.Text = "No catalogue is installed on this PC yet."; return; }
        var dlg = new SaveFileDialog { Filter = "Catalogue snapshot (*.zip)|*.zip", FileName = "narrative-models-catalogue-" + Services.Catalogue.Active.Revision[..12] + ".zip" };
        if (dlg.ShowDialog(this) != true) return;
        try { Services.Catalogue.ExportSnapshot(dlg.FileName); Status.Text = "Catalogue snapshot saved to " + dlg.FileName; }
        catch (Exception ex) { Status.Text = "Snapshot export failed: " + ex.Message; }
    }

    async void OnImportSnapshot(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Catalogue snapshot (*.zip)|*.zip" };
        if (dlg.ShowDialog(this) != true || Owner is not MainWindow main) return;
        Status.Text = "Importing and verifying the snapshot…";
        await main.ImportSnapshotFrom(dlg.FileName);
        Status.Text = Services.Settings.LastSyncMessage;
    }
}
