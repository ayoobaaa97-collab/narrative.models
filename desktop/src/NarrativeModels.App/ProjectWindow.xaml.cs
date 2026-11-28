using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NarrativeModels.Core;

namespace NarrativeModels.App;

public sealed class ProjectItemVm
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Image { get; init; } = "";
    public string Note { get; init; } = "";
    public bool Known { get; init; }
    public int Quantity { get; set; }
    public string Status { get; init; } = "Shortlisted";
    public string Notes { get; init; } = "";
    public string[] Statuses => WorkspaceStore.ItemStatuses;
    public string RemoveLabel => "Remove " + Name + " from project";
}

public partial class ProjectWindow : Window
{
    static WorkspaceStore Workspace => Services.Workspace;
    bool loading;

    public ProjectWindow()
    {
        InitializeComponent();
        ProjectStatus.ItemsSource = WorkspaceStore.ProjectStatuses;
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        // Commit a quantity or note that still has keyboard focus when the window closes.
        Closing += (_, _) => { if (System.Windows.Input.Keyboard.FocusedElement is TextBox tb && tb.Tag is string) Picker.Focus(); };
        Render();
    }

    void Render()
    {
        loading = true;
        var p = Workspace.ActiveProject;
        Picker.ItemsSource = null; Picker.ItemsSource = Workspace.Projects; Picker.SelectedItem = p;
        ProjectStatus.SelectedItem = p.Status;
        RenameBox.Text = p.Name;
        var known = Services.Catalogue.Active != null ? Services.Catalogue.ExistingKeys(p.Items.Keys) : [];
        Items.ItemsSource = p.Items.Select(kv =>
        {
            var isKnown = known.Contains(kv.Key);
            var a = isKnown ? Services.Catalogue.GetAsset(kv.Key) : null;
            Workspace.Snapshots.TryGetValue(kv.Key, out var snap);
            string S(string k) => snap?[k] is JsonValue v && v.TryGetValue<string>(out var t) ? t : "";
            return new ProjectItemVm
            {
                Id = kv.Key, Name = a?.Name ?? (S("name") is { Length: > 0 } n ? n : kv.Key), Image = a?.Image ?? S("image"), Known = isKnown,
                Note = isKnown ? a!.Category + " · " + Taxonomy.TypeLabel(a.Type) : "Retained reference · not in the current catalogue release (" + kv.Key + ")",
                Quantity = kv.Value.Quantity, Status = kv.Value.Status, Notes = kv.Value.Notes,
            };
        }).ToList();
        Summary.Text = $"{p.Items.Count} references · {p.Items.Values.Sum(i => i.Quantity)} total quantity";
        ExportButton.IsEnabled = CacheButton.IsEnabled = p.Items.Count > 0;
        loading = false;
    }

    void OnPick(object s, SelectionChangedEventArgs e)
    {
        if (loading || Picker.SelectedItem is not Project p) return;
        Workspace.ActiveProjectId = p.Id; Workspace.Save(); Render();
    }

    void OnProjectStatus(object s, SelectionChangedEventArgs e)
    {
        if (loading || ProjectStatus.SelectedItem is not string st) return;
        Workspace.ActiveProject.Status = st; Workspace.Save();
    }

    void OnRename(object s, RoutedEventArgs e)
    {
        if (RenameBox.Text.Trim().Length == 0) return;
        Workspace.ActiveProject.Name = RenameBox.Text.Trim(); Workspace.Save(); Render();
    }

    void OnCreate(object s, RoutedEventArgs e)
    {
        if (NewName.Text.Trim().Length == 0) { NewName.Focus(); return; }
        var p = WorkspaceStore.NewProject(NewName.Text);
        Workspace.Projects.Add(p); Workspace.ActiveProjectId = p.Id; Workspace.Save();
        NewName.Clear(); Render();
    }

    void OnRemove(object s, RoutedEventArgs e)
    {
        var id = (string)((FrameworkElement)s).Tag;
        Workspace.ToggleProjectItem(id, Services.Catalogue.Active != null ? Services.Catalogue.GetAsset(id) : null);
        Render();
    }

    void OnOpen(object s, RoutedEventArgs e) => (Owner as MainWindow)?.OpenDetail((string)((FrameworkElement)s).Tag, s as System.Windows.IInputElement);

    void OnQty(object s, RoutedEventArgs e)
    {
        var tb = (TextBox)s;
        var q = int.TryParse(tb.Text, out var n) ? n : 1;
        Workspace.UpdateItem((string)tb.Tag, quantity: q);
        tb.Text = Workspace.ActiveProject.Items[(string)tb.Tag].Quantity.ToString();
        Summary.Text = $"{Workspace.ActiveProject.Items.Count} references · {Workspace.ActiveProject.Items.Values.Sum(i => i.Quantity)} total quantity";
    }

    void OnItemStatus(object s, SelectionChangedEventArgs e)
    {
        if (loading || s is not ComboBox cb || cb.SelectedItem is not string st || !cb.IsLoaded) return;
        Workspace.UpdateItem((string)cb.Tag, status: st);
    }

    void OnNotes(object s, RoutedEventArgs e) { var tb = (TextBox)s; Workspace.UpdateItem((string)tb.Tag, notes: tb.Text); }

    void OnExport(object s, RoutedEventArgs e)
    {
        var p = Workspace.ActiveProject;
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = System.Text.RegularExpressions.Regex.Replace(p.Name, "[^a-zA-Z0-9_-]", "_") + "_Selection.csv" };
        if (dlg.ShowDialog(this) != true) return;
        File.WriteAllText(dlg.FileName, Workspace.ExportCsv(p, id => Services.Catalogue.Active != null ? Services.Catalogue.GetAsset(id) : null), new UTF8Encoding(false));
        Status.Text = "Project selection exported to " + dlg.FileName;
    }

    async void OnCache(object s, RoutedEventArgs e)
    {
        CacheButton.IsEnabled = false;
        var images = Workspace.ActiveProject.Items.Keys.Select(id => Services.Catalogue.Active != null ? Services.Catalogue.GetAsset(id) : null).Where(a => a != null)
            .SelectMany(a => a!.Sources.Select(x => x.Image).Append(a.Image)).Where(i => i.Length > 0).Distinct().ToList();
        int ok = 0, failed = 0;
        foreach (var img in images)
        {
            Status.Text = $"Caching previews {ok + failed + 1}/{images.Count}…";
            var (path, _) = await Services.Thumbs.GetAsync(img, default);
            if (path != null) ok++; else failed++;
        }
        Status.Text = $"{ok} previews cached for offline use" + (failed > 0 ? $"; {failed} unavailable at the source" : "") + ". Model archives are not downloaded.";
        CacheButton.IsEnabled = true;
    }
}
