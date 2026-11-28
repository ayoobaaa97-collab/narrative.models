using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NarrativeModels.Core;

namespace NarrativeModels.App;

public sealed record GalleryThumb(int Index, string Image, string Label, Brush Border);

public partial class DetailWindow : Window
{
    readonly NormalizedAsset asset;
    readonly List<(string Image, string Channel)> gallery = [];
    int index;
    bool loading = true;
    static WorkspaceStore Workspace => Services.Workspace;

    public DetailWindow(NormalizedAsset asset, string channelKey)
    {
        InitializeComponent();
        this.asset = asset;
        Title = asset.Name + " — narrative.models";
        KeyDown += OnKey;

        var seen = new HashSet<string>();
        foreach (var s in asset.Sources)
            if (s.Image.Length > 0 && seen.Add(s.ImageSha256.Length > 0 ? s.ImageSha256 : s.Image)) gallery.Add((s.Image, s.Channel));
        if (asset.Image.Length > 0 && gallery.Count == 0) gallery.Add((asset.Image, asset.PrimarySource()?.Channel ?? "Original source"));

        Category.Text = string.Join(" / ", new[] { asset.Category, asset.Subcategory }.Where(s => s.Length > 0)).ToUpperInvariant();
        AssetName.Text = asset.Name;
        IdLine.Text = asset.ModelId.Length > 0
            ? (asset.Shared ? "Claimed model ID " : "Model ID · ") + asset.ModelId + "   ·   catalogue reference " + asset.Key
            : "Catalogue reference · " + asset.Key + " · model ID unavailable"
              + (asset.ClaimedIds.Count > 0 ? "   ·   claimed IDs held for comparison: " + string.Join(", ", asset.ClaimedIds) : "");
        if (asset.IdentityConflict)
        {
            ConflictWarning.Visibility = Visibility.Visible;
            ConflictText.Text = "Identity conflict: the source claims differ, so no ID is shown as verified and copying is disabled. Claimed IDs: "
                + (asset.ClaimedIds.Count > 0 ? string.Join(", ", asset.ClaimedIds) : "none") + (asset.IdentityConflictReason.Length > 0 ? ". " + asset.IdentityConflictReason : "");
        }
        foreach (var t in asset.Tags)
            Tags.Children.Add(new Border { Background = (Brush)FindResource("Pale"), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 6, 6), Child = new TextBlock { Text = t, FontSize = 12 } });

        var primary = asset.PrimarySource(channelKey);
        Fact(Facts, "Asset type", Taxonomy.TypeLabel(asset.Type));
        Fact(Facts, "Category", asset.TreePath + (asset.Category.Length > 0 && asset.Category != asset.TreeSub ? "  ·  source category: " + asset.Category : ""));
        if (asset.Shared && asset.SourceCategory.Length > 0 && asset.SourceCategory != asset.Category) Fact(Facts, "Source category", asset.SourceCategory + " (as published by the source; kept alongside the catalogue category)");
        Fact(Facts, "Source", primary == null ? "Source unavailable" : primary.Channel + (FormatDate(primary.Date.Length > 0 ? primary.Date : asset.Date) is { Length: > 0 } d ? " · posted " + d : ""));
        Fact(Facts, "Renderer", asset.Renderer);
        Fact(Facts, "Rooms", asset.Rooms.Count > 0 ? string.Join(", ", asset.Rooms) : "Not specified");
        Fact(Facts, "Classification", Taxonomy.Reviews[asset.Review] + (asset.ClassificationConfidence.Length > 0 ? " · " + asset.ClassificationConfidence + " confidence" : ""));
        Fact(Facts, "Archive name", asset.ArchiveNames.Count > 0 ? string.Join(" | ", asset.ArchiveNames) : "No associated archive filename");
        if (asset.ArchiveNames.Count > 0 && asset.AssociatedArchiveNames.Count == 0)
            Fact(Facts, "", "Filename from source metadata only — an archive filename alone does not establish a downloadable archive post.");

        // Apps and plugins: source-stated compatibility, never a tested claim.
        var rows = asset.SoftwareRows.ToList();
        if (rows.Count == 0 && asset.SoftwareVersion.Length > 0 && asset.Type is "app" or "plugin_script") rows.Add(("Host version stated", asset.SoftwareVersion));
        if (asset.Type is "app" or "plugin_script")
        {
            SoftwarePanel.Visibility = Visibility.Visible;
            if (rows.Count == 0) rows.Add(("Compatibility", "Not stated by the source"));
            foreach (var (l, v) in rows) Fact(SoftwareFacts, l, v);
        }

        foreach (var s in asset.Sources)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            panel.Children.Add(new TextBlock { Text = s.Channel, FontWeight = FontWeights.SemiBold });
            foreach (var a in s.ArchiveLinks)
            {
                panel.Children.Add(Link("Open archive post ↗  " + (a.Filename.Length > 0 ? a.Filename : "Associated archive"), a.Source));
                if (a.Evidence.Length > 0) panel.Children.Add(new TextBlock { Text = "Association evidence: " + AssetNormalizer.EvidenceLabel(a.Evidence), Style = (Style)FindResource("Small"), FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) });
            }
            if (s.PreviewLink.Length > 0) panel.Children.Add(Link(AssetNormalizer.PreviewLabel(asset, s) + " ↗", s.PreviewLink));
            if (s.ContactLink.Length > 0) panel.Children.Add(Link("Open contact link ↗", s.ContactLink));
            panel.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Small"), FontSize = 11.5,
                Text = (s.LinkStatus == "verified" ? "Source link checked" : "Source link retained; current availability not checked")
                    + (s.ArchiveLinks.Count > 0 ? " · archive association from source metadata" : "") + " · may require Telegram membership",
            });
            SourceOptions.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8), Child = panel });
        }
        if (asset.Sources.Count == 0) SourceOptions.Children.Add(new TextBlock { Text = "No usable source link is available." });
        Disclaimer.Text = (asset.Availability == "contact" ? "The source requires an inquiry; no model archive is directly linked. " : "")
            + "Links open original sources in your browser. Model files have not been downloaded or tested by this catalogue. Availability and usage rights depend on the source.";

        CopyId.IsEnabled = asset.ModelId.Length > 0;
        CopyId.Content = asset.IdentityConflict ? "ID copy disabled (conflict)" : asset.ModelId.Length > 0 ? "Copy model ID" : "Model ID unavailable";
        CopyArchive.IsEnabled = asset.AssociatedArchiveNames.Count > 0;
        CopyArchive.Content = asset.AssociatedArchiveNames.Count > 1 ? "Copy archive filenames" : "Copy archive filename";

        Caption.Text = asset.Caption.Length > 0 ? asset.Caption : "No original caption retained.";
        if (asset.TreeEvidence.Length > 0)
            Evidence.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4), Text = $"category tree · {asset.TreePath} — {asset.TreeEvidence}. Rule-based placement; not visually reviewed." });
        foreach (var ev in asset.ClassificationEvidence)
            Evidence.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4), Inlines = { new System.Windows.Documents.Run(ev.Kind.Replace('_', ' ')) { FontWeight = FontWeights.SemiBold }, new System.Windows.Documents.Run(" · " + ev.Text) } });
        if (asset.ClassificationReason.Length > 0 && !asset.ClassificationEvidence.Any(e => e.Text == asset.ClassificationReason))
            Evidence.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Classification correction · " + asset.ClassificationReason });

        PersonalStatus.ItemsSource = WorkspaceStore.ReviewStatuses.Select(s => s.Length == 0 ? "Not reviewed by me" : s).ToList();
        Workspace.Personal.TryGetValue(asset.Key, out var pr);
        PersonalStatus.SelectedIndex = Math.Max(0, Array.IndexOf(WorkspaceStore.ReviewStatuses, pr?.Status ?? ""));
        PersonalNotes.Text = pr?.Notes ?? "";
        loading = false;
        Buttons();
        ShowImage(0);
        Loaded += (_, _) => { if (ActualWidth < 860) GalleryColumn.Width = new GridLength(0.8, GridUnitType.Star); AssetName.Focus(); (CopyId.IsEnabled ? CopyId : SelectButton).Focus(); };
    }

    static string FormatDate(string iso) => DateTimeOffset.TryParse(iso, out var d) ? d.ToString("d MMM yyyy") : "";

    void Fact(Grid grid, string label, string value)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new TextBlock { Text = label, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 4, 8, 4) };
        var v = new TextBox { Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        Grid.SetRow(l, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
        grid.Children.Add(l); grid.Children.Add(v);
    }

    Button Link(string text, string url)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("LinkButton"), Tag = url, ToolTip = url };
        b.Click += (_, _) => Services.OpenUrl(url);
        return b;
    }

    void ShowImage(int i)
    {
        index = Math.Clamp(i, 0, Math.Max(0, gallery.Count - 1));
        MainImage.Reference = gallery.Count > 0 ? gallery[index].Image : "";
        GalleryCount.Text = gallery.Count > 0 ? $"{index + 1} / {gallery.Count}" : "No retained image";
        PrevButton.Visibility = NextButton.Visibility = gallery.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PrevButton.IsEnabled = index > 0; NextButton.IsEnabled = index < gallery.Count - 1;
        Thumbs.ItemsSource = gallery.Count > 1 ? gallery.Select((g, n) => new GalleryThumb(n, g.Image, $"View source image {n + 1} from {g.Channel}", n == index ? (Brush)FindResource("Ink") : (Brush)FindResource("Line"))).ToList() : null;
    }

    void OnPrev(object s, RoutedEventArgs e) => ShowImage(index - 1);
    void OnNext(object s, RoutedEventArgs e) => ShowImage(index + 1);
    void OnThumb(object s, RoutedEventArgs e) => ShowImage((int)((FrameworkElement)s).Tag);

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { SavePersonal(); Close(); }
        if (Keyboard.FocusedElement is TextBox or ComboBox) return;
        if (e.Key == Key.Left) ShowImage(index - 1);
        if (e.Key == Key.Right) ShowImage(index + 1);
    }

    void Buttons()
    {
        FavButton.Content = Workspace.Favourites.Contains(asset.Key) ? "Remove favourite" : "Save favourite";
        SelectButton.Content = Workspace.ActiveProject.Items.ContainsKey(asset.Key) ? "Remove from project" : "Add to project";
        SelectButton.ToolTip = "Project: " + Workspace.ActiveProject.Name;
    }

    void OnFavourite(object s, RoutedEventArgs e) { Workspace.ToggleFavourite(asset.Key, asset); Buttons(); }
    void OnSelect(object s, RoutedEventArgs e) { Workspace.ToggleProjectItem(asset.Key, asset); Buttons(); }

    void OnCopyId(object s, RoutedEventArgs e)
    {
        if (asset.ModelId.Length == 0 || asset.IdentityConflict) return;
        Clipboard.SetText(asset.ModelId);
        CopyId.Content = "Model ID copied";
    }

    void OnCopyArchive(object s, RoutedEventArgs e)
    {
        if (asset.AssociatedArchiveNames.Count == 0) return;
        Clipboard.SetText(string.Join(Environment.NewLine, asset.AssociatedArchiveNames));
        CopyArchive.Content = asset.AssociatedArchiveNames.Count > 1 ? "Archive filenames copied" : "Archive filename copied";
    }

    void OnPersonalChanged(object s, SelectionChangedEventArgs e) { if (!loading) SavePersonal(); }
    void OnNotesLostFocus(object s, RoutedEventArgs e) => SavePersonal();

    void SavePersonal()
    {
        var status = WorkspaceStore.ReviewStatuses[Math.Max(0, PersonalStatus.SelectedIndex)];
        Workspace.Personal.TryGetValue(asset.Key, out var pr);
        if ((pr?.Status ?? "") == status && (pr?.Notes ?? "") == PersonalNotes.Text) return;
        Workspace.SetPersonal(asset, status, PersonalNotes.Text);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { SavePersonal(); base.OnClosing(e); }
}
