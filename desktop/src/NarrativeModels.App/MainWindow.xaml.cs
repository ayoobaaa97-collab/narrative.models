using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using NarrativeModels.Core;

namespace NarrativeModels.App;

public sealed class SectionItem
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string Icon { get; init; }
    public string CountText { get; set; } = "";
    public bool IsActive { get; set; }
}

public sealed class TreeItemVm
{
    public required string Value { get; init; }
    public required string Label { get; init; }
    public string CountText { get; init; } = "";
    public bool IsActive { get; init; }
    public bool IsSub { get; init; }
    public Thickness Indent => new(IsSub ? 16 : 0, 0, 0, 0);
    public FontWeight Weight => IsSub ? FontWeights.Normal : FontWeights.SemiBold;
}

public sealed class CardVm(AssetCard card, double imageHeight, bool fav, bool selected, bool comfortable)
{
    static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x28, 0x27, 0x22));
    static readonly Brush Paper = new SolidColorBrush(Color.FromRgb(0xF1, 0xED, 0xE4));
    static readonly Brush White = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
    public AssetCard Card => card;
    public double ImageHeight => imageHeight;
    public string FavGlyph => fav ? "♥" : "♡";
    public string FavLabel => (fav ? "Remove favourite: " : "Save favourite: ") + card.Name;
    public string SelectGlyph => selected ? "✓" : "+";
    public string SelectLabel => (selected ? "Remove from project: " : "Add to project: ") + card.Name;
    public Brush SelectBackground => selected ? Ink : White;
    public Brush SelectForeground => selected ? Paper : Ink;
    public string OpenLabel => "View " + card.Name;
    public bool HasAction => card.ActionUrl.Length > 0;
    public string ActionText => HasAction ? card.ActionLabel + " ↗" : "Source unavailable";
    public Visibility DetailVisibility => comfortable ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Visibility => Visibility.Visible;
}

public sealed class RowVm
{
    public required List<CardVm> Cards { get; init; }
    public required int Columns { get; init; }
}

public sealed class FabVm
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Url { get; init; }
    public string Preview { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Description { get; init; } = "";
    public string Formats { get; init; } = "";
    public string PriceLine { get; init; } = "";
    public string LicenceLine { get; init; } = "";
    public string AccountLine { get; init; } = "";
    public string DiskLine { get; init; } = "";
    public string AcquiredToggleText { get; init; } = "";
    public bool LocalExists { get; init; }
}

public sealed class CollectionVm
{
    public required string Name { get; init; }
    public string Status { get; init; } = "";
    public string CountText { get; init; } = "";
    public string Key { get; init; } = "";
    public Visibility BrowseVisibility => Key.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class ResourceVm
{
    public required string Name { get; init; }
    public string Status { get; init; } = "";
    public string Description { get; init; } = "";
    public string Url { get; init; } = "";
    public string Footer { get; init; } = "";
}

public partial class MainWindow : Window
{
    public static readonly RoutedCommand FocusSearch = new();
    public static readonly RoutedCommand RefreshCatalogue = new();
    const int PageSize = 120;

    static CatalogueStore Catalogue => Services.Catalogue;
    static WorkspaceStore Workspace => Services.Workspace;

    readonly ObservableCollection<RowVm> rows = [];
    readonly List<AssetCard> loaded = [];
    readonly DispatcherTimer searchDebounce = new() { Interval = TimeSpan.FromMilliseconds(160) };
    readonly DispatcherTimer weeklyTimer = new() { Interval = TimeSpan.FromHours(1) };
    List<SectionItem> sections = [];
    CancellationTokenSource? searchCts, syncCts;
    string view = "browse", section = "all";
    int total;
    bool loadingMore, suppressFilterEvents, catalogueReady;
    List<Facet> channelFacets = [];

    public MainWindow()
    {
        InitializeComponent();
        Title = "narrative.models — Studio Library";
        Gallery.ItemsSource = rows;
        searchDebounce.Tick += (_, _) => { searchDebounce.Stop(); Refresh(); };
        weeklyTimer.Tick += async (_, _) => { if (Services.Settings.CheckDue(DateTimeOffset.Now)) await RunSync(silent: true); };
        Loaded += OnLoaded;
        SizeChanged += (_, _) => ApplyResponsiveLayout();
        PreviewKeyDown += OnWindowKey;
        Closing += (_, _) => { syncCts?.Cancel(); Services.SaveSettings(); };
        SetFilterPlaceholders();
        UpdateCounters();
    }

    // ----- Startup, sync and offline handling -----

    async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        ApplyResponsiveLayout();
        if (!Catalogue.Open() && Catalogue.LocalRebuildSource is { } rebuild)
        {
            // Upgraded from an older app version: rebuild the local catalogue from its own verified files (works offline).
            ShowEmpty("Updating your local catalogue", "This version adds the category tree. Your saved release is being rebuilt from the files already on this PC; no download is needed.", showRetry: false);
            var lastCheck = Services.Settings.LastCheckAttempt;
            await RunSync(silent: false, source: new FolderReleaseSource(rebuild));
            Services.Settings.LastCheckAttempt = lastCheck;   // a local rebuild is not this week's update check
            weeklyTimer.Start();
            if (catalogueReady && Services.Settings.CheckDue(DateTimeOffset.Now)) await RunSync(silent: true);
            return;
        }
        if (catalogueReady || Catalogue.Active != null)
        {
            OnCatalogueReady();
            if (Catalogue.RecoveryNote != null) SetStatus(Catalogue.RecoveryNote);
            weeklyTimer.Start();
            // A missed weekly check runs on the next launch, in the background.
            if (Services.Settings.CheckDue(DateTimeOffset.Now)) await RunSync(silent: true);
        }
        else
        {
            ShowEmpty("Preparing the studio catalogue", "Downloading the published release for the first time. The reviewed base catalogue becomes browseable as soon as it is imported.", showRetry: false);
            await RunSync(silent: false);
            weeklyTimer.Start();
        }
    }

    void OnCatalogueReady()
    {
        catalogueReady = true;
        Services.Thumbs.SiteBase = Services.Settings.SiteBase;
        MigrateWorkspace();
        PopulateFacets();
        RenderSections();
        Refresh();
        UpdateStatusLine();
    }

    void MigrateWorkspace()
    {
        try { Workspace.Migrate(Catalogue.Aliases()); } catch (Exception ex) { Services.Paths.Log("Migrate: " + ex.Message); }
    }

    async Task RunSync(bool silent, IReleaseSource? source = null, string? snapshotZip = null)
    {
        if (syncCts != null) return;
        syncCts = new CancellationTokenSource();
        var ct = syncCts.Token;
        SyncProgress.Visibility = CancelSync.Visibility = Visibility.Visible;
        RefreshNow.IsEnabled = false;
        var previewShown = false;
        var progress = new Progress<SyncProgress>(p =>
        {
            if (p.Total > 0) { SyncProgress.IsIndeterminate = false; SyncProgress.Maximum = p.Total; SyncProgress.Value = p.Done; }
            else SyncProgress.IsIndeterminate = true;
            if (p.Stage == "BaseReady" && Catalogue.IsPreview && !previewShown)
            {
                previewShown = true;
                PopulateFacets(); RenderSections(); Refresh();
                SetStatus($"Browsing the reviewed base catalogue ({p.Done:N0} records) while the shared library imports…");
            }
            else if (!silent || p.Stage != "Reading release") SetStatus($"{p.Stage}{(p.Total > 1 ? $" {p.Done}/{p.Total}" : "")}{(p.Detail.Length > 0 && p.Stage != "BaseReady" ? " · " + p.Detail : "")}");
        });
        Services.Settings.LastCheckAttempt = DateTimeOffset.Now;
        HttpReleaseSource? http = null;
        try
        {
            SyncResult result;
            if (snapshotZip != null) result = await Catalogue.ImportSnapshotAsync(snapshotZip, progress, ct);
            else
            {
                source ??= http = new HttpReleaseSource(new Uri(Services.Settings.ReleaseUrl));
                result = await Catalogue.SyncAsync(source, progress, ct);
            }
            Services.Settings.LastSuccessfulSync = DateTimeOffset.Now;
            Services.Settings.LastSyncMessage = result.Changed
                ? $"Release {result.Revision[..12]} installed: {result.Stats.Total:N0} entries, {result.DownloadedFiles} files downloaded, {result.ReusedFiles} reused, {result.Elapsed.TotalSeconds:F0} s."
                : $"Already current (release {result.Revision[..12]}).";
            Services.SaveSettings();
            if (result.Changed || !catalogueReady) OnCatalogueReady();
            SetStatus(Services.Settings.LastSyncMessage);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            SetStatus("Refresh cancelled. The last complete catalogue is still in use.");
            if (!catalogueReady) ShowOffline("Catalogue download cancelled.");
        }
        catch (UnsupportedSchemaException ex)
        {
            Services.Settings.LastSyncMessage = ex.Message; Services.SaveSettings();
            SetStatus(ex.Message);
            MessageBox.Show(this, ex.Message, "Update narrative.models", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (!catalogueReady) ShowOffline(ex.Message);
        }
        catch (Exception ex)
        {
            Services.Paths.Log("Sync failed: " + ex);
            var offline = ex is HttpRequestException or System.Net.Sockets.SocketException || ex.InnerException is System.Net.Sockets.SocketException;
            var msg = offline ? "Offline — the published catalogue could not be reached." : "Refresh failed: " + ex.Message;
            Services.Settings.LastSyncMessage = msg; Services.SaveSettings();
            SetStatus(msg + (catalogueReady ? " Using the last complete local release." : ""));
            if (!catalogueReady) { if (Catalogue.Open()) OnCatalogueReady(); else ShowOffline(msg); }
        }
        finally
        {
            http?.Dispose();
            syncCts.Dispose(); syncCts = null;
            SyncProgress.Visibility = CancelSync.Visibility = Visibility.Collapsed;
            RefreshNow.IsEnabled = true;
            UpdateStatusLine();
        }
    }

    void ShowOffline(string reason)
    {
        catalogueReady = false;
        rows.Clear();
        ShowEmpty("Catalogue not available yet", reason + " Connect to the internet and retry, or import a catalogue snapshot exported from another studio PC (Backup & restore → Export catalogue snapshot).", showRetry: true);
        ResultCount.Text = "No local catalogue";
    }

    void ShowEmpty(string title, string text, bool showRetry)
    {
        EmptyState.Visibility = Visibility.Visible;
        EmptyTitle.Text = title; EmptyText.Text = text;
        EmptyReset.Visibility = Visibility.Collapsed;
        EmptyRetry.Visibility = EmptySnapshot.Visibility = showRetry ? Visibility.Visible : Visibility.Collapsed;
        ResourceList.ItemsSource = null;
    }

    void SetStatus(string text) => StatusLine.Text = text;

    void UpdateStatusLine()
    {
        var s = Services.Settings;
        var rel = Catalogue.Active;
        var parts = new List<string>();
        if (rel != null) parts.Add($"Release {rel.Revision[..12]} · installed {rel.ActivatedAt.ToLocalTime():d MMM yyyy HH:mm}");
        if (s.LastSuccessfulSync != null) parts.Add($"last successful sync {s.LastSuccessfulSync.Value.ToLocalTime():d MMM yyyy HH:mm}");
        if (Catalogue.Stats != null) parts.Add($"{Catalogue.Stats.Total:N0} indexed entries · archives not downloaded");
        if (syncCts == null && parts.Count > 0) StatusLine.Text = string.Join(" · ", parts);
        SourcesLine.Text = channelFacets.Count + " indexed channels";
        TotalCount.Text = Catalogue.Stats?.Total.ToString("N0") ?? (catalogueReady || Catalogue.IsPreview ? Catalogue.SectionCounts()["all"].ToString("N0") : "—");
    }

    void OnRefreshNow(object sender, RoutedEventArgs e) => _ = RunSync(silent: false);
    void OnRefreshNow(object sender, ExecutedRoutedEventArgs e) => _ = RunSync(silent: false);
    void OnCancelSync(object sender, RoutedEventArgs e) => syncCts?.Cancel();

    async void OnImportSnapshot(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Catalogue snapshot (*.zip)|*.zip", Title = "Import a catalogue snapshot from another studio PC" };
        if (dlg.ShowDialog(this) == true) await RunSync(false, snapshotZip: dlg.FileName);
    }

    public Task ImportSnapshotFrom(string zip) => RunSync(false, snapshotZip: zip);
    public Task RefreshFromSettings() => RunSync(false);

    // ----- Facets and sections -----

    void SetFilterPlaceholders()
    {
        suppressFilterEvents = true;
        foreach (var (box, label) in new[] { (CategoryFilter, "All categories"), (SourceCategoryFilter, "All source categories"), (ChannelFilter, "All channels"), (MaterialFilter, "All materials & styles"), (RendererFilter, "All renderers"), (RoomFilter, "All rooms") })
        { box.ItemsSource = new List<Facet> { new("", label, 0) }; box.SelectedIndex = 0; }
        ReviewFilter.ItemsSource = new List<Facet> { new("", "All review states", 0) }.Concat(Taxonomy.Reviews.Select(kv => new Facet(kv.Key, kv.Value, 0))).ToList();
        AvailabilityFilter.ItemsSource = new List<Facet> { new("", "All source types", 0) }.Concat(Taxonomy.Availability.Select(kv => new Facet(kv.Key, kv.Value, 0))).ToList();
        ReviewFilter.SelectedIndex = AvailabilityFilter.SelectedIndex = 0;
        suppressFilterEvents = false;
    }

    static List<Facet> WithAll(string label, IEnumerable<Facet> items, bool counts = true) =>
        new List<Facet> { new("", label, 0) }.Concat(items.Select(f => counts ? f with { Label = $"{f.Label} ({f.Count:N0})" } : f)).ToList();

    void PopulateFacets()
    {
        suppressFilterEvents = true;
        try
        {
            channelFacets = Catalogue.Channels();
            ChannelFilter.ItemsSource = WithAll("All channels", channelFacets); ChannelFilter.SelectedIndex = 0;
            MaterialFilter.ItemsSource = WithAll("All materials & styles", Catalogue.Tags(), counts: false); MaterialFilter.SelectedIndex = 0;
            RendererFilter.ItemsSource = WithAll("All renderers", Catalogue.Renderers(), counts: false); RendererFilter.SelectedIndex = 0;
            RoomFilter.ItemsSource = WithAll("All rooms", Catalogue.Rooms(), counts: false); RoomFilter.SelectedIndex = 0;
            PopulateCategories();
            ChannelCount.Text = channelFacets.Count.ToString();
        }
        finally { suppressFilterEvents = false; }
    }

    /// <summary>Changing sections refreshes the category options valid for that section (app.js populateCategories()).</summary>
    void PopulateCategories()
    {
        var was = suppressFilterEvents; suppressFilterEvents = true;
        var currentSource = (SourceCategoryFilter.SelectedItem as Facet)?.Value ?? "";
        var sources = WithAll("All source categories", Catalogue.Categories(section));
        SourceCategoryFilter.ItemsSource = sources;
        SourceCategoryFilter.SelectedItem = sources.FirstOrDefault(f => f.Value == currentSource) ?? sources[0];
        // Category tree v2: groups and their subcategories, valid for the selected section.
        var current = (CategoryFilter.SelectedItem as Facet)?.Value ?? "";
        tree = Catalogue.Tree(section);
        var list = new List<Facet> { new("", "All categories", 0) };
        foreach (var (g, n, subs) in tree)
        {
            list.Add(new Facet("g:" + g, $"{g} ({n:N0})", n));
            foreach (var (s, c) in subs) list.Add(new Facet("s:" + g + CatalogueStore.TreeSep + s, $"      {s} ({c:N0})", c));
        }
        CategoryFilter.ItemsSource = list;
        CategoryFilter.SelectedItem = list.FirstOrDefault(f => f.Value == current) ?? list[0];
        suppressFilterEvents = was;
        RenderTree();
    }

    List<(string Group, int Count, List<(string Sub, int Count)> Subs)> tree = [];

    void RenderTree()
    {
        var sel = Sel(CategoryFilter);
        var activeGroup = sel.Length > 2 ? sel[2..].Split(CatalogueStore.TreeSep)[0] : "";
        var items = new List<TreeItemVm> { new() { Value = "", Label = "All categories", CountText = tree.Sum(t => t.Count).ToString("N0"), IsActive = sel.Length == 0 } };
        foreach (var (g, n, subs) in tree)
        {
            items.Add(new TreeItemVm { Value = "g:" + g, Label = (activeGroup == g ? "▾ " : "▸ ") + g, CountText = n.ToString("N0"), IsActive = sel == "g:" + g });
            if (activeGroup == g)
                foreach (var (s, c) in subs) items.Add(new TreeItemVm { Value = "s:" + g + CatalogueStore.TreeSep + s, Label = s, CountText = c.ToString("N0"), IsSub = true, IsActive = sel == "s:" + g + CatalogueStore.TreeSep + s });
        }
        TreeList.ItemsSource = items;
    }

    void OnTreeItem(object sender, RoutedEventArgs e)
    {
        var value = (string)((FrameworkElement)sender).Tag;
        CategoryFilter.SelectedItem = (CategoryFilter.ItemsSource as List<Facet>)?.FirstOrDefault(f => f.Value == value);
        if (view == "collections") SetView("browse");
    }

    void RenderSections()
    {
        var counts = catalogueReady || Catalogue.IsPreview ? Catalogue.SectionCounts() : new Dictionary<string, int>();
        sections = Taxonomy.Sections.Select(s => new SectionItem { Id = s.Id, Label = s.Label, Icon = s.Icon, CountText = counts.TryGetValue(s.Id, out var n) ? n.ToString("N0") : "0", IsActive = s.Id == section }).ToList();
        SectionList.ItemsSource = sections;
    }

    // ----- Query and gallery -----

    string Sel(ComboBox box) => (box.SelectedItem as Facet)?.Value ?? "";

    CatalogueQuery CurrentQuery() => new()
    {
        Text = SearchBox.Text, Section = section, Tree = Sel(CategoryFilter), Category = Sel(SourceCategoryFilter), ChannelKey = Sel(ChannelFilter), Tag = Sel(MaterialFilter),
        Renderer = Sel(RendererFilter), Room = Sel(RoomFilter), Review = Sel(ReviewFilter), Availability = Sel(AvailabilityFilter),
        Sort = (SortBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "newest",
        OnlyKeys = view == "favourites" ? Workspace.Favourites.ToList() : null,
    };

    async void Refresh()
    {
        if (!catalogueReady && !Catalogue.IsPreview) return;
        searchCts?.Cancel();
        searchCts = new CancellationTokenSource();
        var ct = searchCts.Token;
        var q = CurrentQuery();
        UpdateChips(q);
        var treeSel = Sel(CategoryFilter);
        SectionTitle.Text = treeSel.Length > 2 ? treeSel[2..].Split(CatalogueStore.TreeSep).Last() : view == "favourites" ? "Your favourites" : Taxonomy.SectionLabel(section);
        try
        {
            var (n, page) = await Catalogue.SearchAsync(q, 0, PageSize, ct);
            if (ct.IsCancellationRequested) return;
            total = n;
            loaded.Clear(); loaded.AddRange(page);
            BuildRows(scrollTop: true);
            RenderResultState(q);
        }
        catch (OperationCanceledException) { }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ct.IsCancellationRequested || ex.SqliteErrorCode == 9) { }
        catch (Exception ex) { Services.Paths.Log("Search: " + ex); ResultCount.Text = "Search failed: " + ex.Message; }
    }

    async Task LoadMore()
    {
        if (loadingMore || loaded.Count >= total) return;
        loadingMore = true;
        var ct = searchCts?.Token ?? default;
        try
        {
            var (_, page) = await Catalogue.SearchAsync(CurrentQuery(), loaded.Count, PageSize, ct);
            if (ct.IsCancellationRequested) return;
            loaded.AddRange(page);
            BuildRows(scrollTop: false);
            RenderResultState(CurrentQuery());
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Services.Paths.Log("Load more: " + ex.Message); }
        finally { loadingMore = false; }
    }

    int Columns()
    {
        var width = Math.Max(300, GalleryHost.ActualWidth - 20);
        var cardWidth = Workspace.Density switch { "small" => 150, "large" => 290, _ => 210 };
        return Math.Max(1, (int)((width + 14) / (cardWidth + 14)));
    }

    void BuildRows(bool scrollTop)
    {
        var cols = Columns();
        var width = Math.Max(300, GalleryHost.ActualWidth - 20);
        var imageHeight = Math.Floor((width + 14) / cols - 14);
        var comfortable = Workspace.Density != "small";
        var project = Workspace.ActiveProject;
        var vms = loaded.Select(c => new CardVm(c, imageHeight, Workspace.Favourites.Contains(c.Key), project.Items.ContainsKey(c.Key), comfortable)).ToList();
        rows.Clear();
        for (var i = 0; i < vms.Count; i += cols) rows.Add(new RowVm { Cards = vms.Skip(i).Take(cols).ToList(), Columns = cols });
        if (scrollTop && rows.Count > 0) Gallery.ScrollIntoView(rows[0]);
        foreach (var (b, d) in new[] { (DensitySmall, "small"), (DensityMedium, "medium"), (DensityLarge, "large") })
        { var on = Workspace.Density == d; b.Background = (Brush)FindResource(on ? "Ink" : "Surface"); b.Foreground = (Brush)FindResource(on ? "Paper" : "Ink"); }
    }

    void RenderResultState(CatalogueQuery q)
    {
        var retained = view == "favourites" ? Workspace.Favourites.Count - Catalogue.ExistingKeys(Workspace.Favourites).Count : 0;
        ResultCount.Text = $"{total:N0} {(total == 1 ? "asset" : "assets")}" + (loaded.Count < total ? $" · showing {loaded.Count:N0}" : "")
            + (retained > 0 ? $" · {retained} retained reference{(retained == 1 ? "" : "s")} not in this release (see Project)" : "")
            + (Catalogue.IsPreview ? " · shared library still importing" : "");
        var empty = total == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty)
        {
            EmptyTitle.Text = q.HasFilters ? "No assets match these filters" : view == "favourites" ? "No indexed favourites here" : "No imported assets in this section";
            EmptyText.Text = q.HasFilters ? "Try another search or clear your filters." : view == "favourites" ? "Use the heart on any asset to save it here." : "No assets imported yet. Explore the source directory links below, where available.";
            EmptyReset.Visibility = q.HasFilters ? Visibility.Visible : Visibility.Collapsed;
            EmptyRetry.Visibility = EmptySnapshot.Visibility = Visibility.Collapsed;
        }
        RenderResources(empty);
    }

    void RenderResources(bool empty)
    {
        var res = Catalogue.Document("resources.json")?["sources"] as JsonArray;
        var list = section == "all" || view != "browse" || res == null ? [] : res.OfType<JsonObject>()
            .Where(s => s["section"]?.ToString() == section && Text.SafeUrl(s["url"]?.ToString()).Length > 0)
            .Select(s => new ResourceVm
            {
                Name = s["name"]?.ToString() ?? "Source", Status = s["status"]?.ToString() ?? "Directory reference · not imported",
                Description = s["description"]?.ToString() ?? "", Url = s["url"]!.ToString(),
                Footer = "Assets not imported · " + (s["license"] is JsonNode l ? "Publisher license: " + l : "usage rights not verified") + " · no assets counted",
            }).ToList();
        ResourceList.ItemsSource = list;
        if (list.Count > 0 && !empty) { EmptyState.Visibility = Visibility.Collapsed; }
    }

    void UpdateChips(CatalogueQuery q)
    {
        var extra = new[] { q.Category, q.Renderer, q.Room, q.Review, q.Availability }.Count(v => v.Length > 0);
        MoreFiltersButton.Content = extra > 0 ? $"More filters ({extra})" : "More filters";
        ClearFilters.Visibility = q.HasFilters ? Visibility.Visible : Visibility.Collapsed;
    }

    async void OnGalleryScroll(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeight > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 600) await LoadMore();
    }

    void OnGallerySize(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && loaded.Count > 0 && rows.FirstOrDefault()?.Columns != Columns()) BuildRows(scrollTop: false);
    }

    void ApplyResponsiveLayout()
    {
        var narrow = ActualWidth < 980;
        SidebarColumn.Width = new GridLength(narrow ? 72 : 248);
        LogoFull.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        LogoMark.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        StudioName.Visibility = SidebarLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        FeatureColumn.Width = new GridLength(ActualWidth < 1150 ? 0 : 420);
        FeaturedScene.Visibility = ActualWidth < 1150 ? Visibility.Collapsed : Visibility.Visible;
        Intro.Visibility = ActualHeight < 700 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ----- Events -----

    void OnSection(object sender, RoutedEventArgs e)
    {
        section = (string)((FrameworkElement)sender).Tag;
        foreach (var s in sections) s.IsActive = s.Id == section;
        PopulateCategories();
        if (view == "collections") SetView("browse"); else Refresh();
    }

    void OnView(object sender, RoutedEventArgs e) => SetView((string)((FrameworkElement)sender).Tag);

    void SetView(string next)
    {
        view = next;
        TabBrowse.IsChecked = view == "browse"; TabCollections.IsChecked = view == "collections"; TabFavourites.IsChecked = view == "favourites";
        var collections = view == "collections";
        CollectionsView.Visibility = collections ? Visibility.Visible : Visibility.Collapsed;
        Gallery.Visibility = Tools.Visibility = collections ? Visibility.Collapsed : Visibility.Visible;
        if (collections) { EmptyState.Visibility = Visibility.Collapsed; RenderCollections(); }
        else Refresh();
    }

    void OnSearchChanged(object sender, TextChangedEventArgs e) { searchDebounce.Stop(); searchDebounce.Start(); }

    void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { SearchBox.Clear(); e.Handled = true; }
        if (e.Key == Key.Enter) { searchDebounce.Stop(); Refresh(); }
    }

    void OnFilterChanged(object sender, SelectionChangedEventArgs e) { if (!suppressFilterEvents && IsLoaded) { if (sender == CategoryFilter) RenderTree(); Refresh(); } }

    void OnMoreFilters(object sender, RoutedEventArgs e) => MoreFilters.Visibility = MoreFilters.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    void OnClearFilters(object sender, RoutedEventArgs e)
    {
        suppressFilterEvents = true;
        SearchBox.Text = "";
        foreach (var box in new[] { CategoryFilter, SourceCategoryFilter, ChannelFilter, MaterialFilter, RendererFilter, RoomFilter, ReviewFilter, AvailabilityFilter }) box.SelectedIndex = 0;
        suppressFilterEvents = false;
        RenderTree();
        searchDebounce.Stop();
        Refresh();
    }

    void OnDensity(object sender, RoutedEventArgs e)
    {
        Workspace.Density = WorkspaceStore.NormaliseDensity((string)((FrameworkElement)sender).Tag);
        Workspace.Save();
        BuildRows(scrollTop: false);
    }

    void OnFocusSearch(object sender, ExecutedRoutedEventArgs e) { if (view == "collections") SetView("browse"); SearchBox.Focus(); SearchBox.SelectAll(); }

    void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.OemQuestion && Keyboard.FocusedElement is not TextBox && Keyboard.FocusedElement is not ComboBox && Keyboard.Modifiers == ModifierKeys.None)
        { OnFocusSearch(this, null!); e.Handled = true; }
    }

    void OnOpenCard(object sender, RoutedEventArgs e) => OpenDetail((string)((FrameworkElement)sender).Tag, sender as IInputElement);

    public void OpenDetail(string key, IInputElement? returnFocus = null)
    {
        var asset = Catalogue.GetAsset(key);
        if (asset == null) { MessageBox.Show(this, "This reference is not in the current catalogue release. Its project details have been kept.", "narrative.models"); return; }
        var channel = Sel(ChannelFilter);
        var dlg = new DetailWindow(asset, channel) { Owner = this };
        dlg.ShowDialog();
        AfterWorkspaceChange();
        // Return focus to the opening control (or its re-rendered equivalent).
        if (returnFocus is UIElement el && el.IsVisible) el.Focus(); else FocusCard(key);
    }

    void FocusCard(string key)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var btn = FindVisualChildren<Button>(Gallery).FirstOrDefault(b => b.Tag as string == key);
            btn?.Focus();
        }, DispatcherPriority.Loaded);
    }

    static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in FindVisualChildren<T>(c)) yield return d;
        }
    }

    void OnFavCard(object sender, RoutedEventArgs e)
    {
        var key = (string)((FrameworkElement)sender).Tag;
        Workspace.ToggleFavourite(key, Catalogue.GetAsset(key));
        AfterWorkspaceChange();
        FocusCard(key);
    }

    void OnSelectCard(object sender, RoutedEventArgs e)
    {
        var key = (string)((FrameworkElement)sender).Tag;
        Workspace.ToggleProjectItem(key, Catalogue.GetAsset(key));
        AfterWorkspaceChange();
    }

    public void AfterWorkspaceChange()
    {
        UpdateCounters();
        if (view == "favourites") Refresh(); else BuildRows(scrollTop: false);
    }

    void UpdateCounters()
    {
        FavouriteCount.Text = Workspace.Favourites.Count.ToString();
        ProjectCount.Text = Workspace.ActiveProject.Items.Count.ToString();
        ProjectButton.ToolTip = Workspace.ActiveProject.Name;
    }

    void OnCardAction(object sender, RoutedEventArgs e) => Services.OpenUrl(((FrameworkElement)sender).Tag as string);
    void OnFeatured(object sender, RoutedEventArgs e) => Services.OpenUrl("https://t.me/nookstudio/230");
    void OnFabFree(object sender, RoutedEventArgs e) => Services.OpenUrl("https://www.fab.com/sellers/Quixel%20Megascans?is_free=1");
    void OnFabSeller(object sender, RoutedEventArgs e) => Services.OpenUrl("https://www.fab.com/sellers/Quixel%20Megascans");

    void OnQuixel(object sender, RoutedEventArgs e)
    {
        SetView("collections");
        CollectionsView.ScrollToTop();
        QuixelHeading.Focus();
    }

    void OnProject(object sender, RoutedEventArgs e)
    {
        new ProjectWindow { Owner = this }.ShowDialog();
        AfterWorkspaceChange();
        ProjectButton.Focus();
    }

    void OnBackup(object sender, RoutedEventArgs e)
    {
        new BackupWindow { Owner = this }.ShowDialog();
        MigrateWorkspace();
        AfterWorkspaceChange();
    }

    void OnSettings(object sender, RoutedEventArgs e)
    {
        new SettingsWindow { Owner = this }.ShowDialog();
        UpdateStatusLine();
    }

    void OnCoverage(object sender, RoutedEventArgs e) => new CoverageWindow { Owner = this }.ShowDialog();

    // ----- Collections: Quixel Megascans on Fab and source collections -----

    void RenderCollections()
    {
        if (!catalogueReady) return;
        var fab = Catalogue.Document("fab-resources.json");
        var labels = new Dictionary<string, string> { ["model"] = "3D model", ["material_texture"] = "Material", ["scene"] = "Scene" };
        FabList.ItemsSource = (fab?["items"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(i => i["publisher"]?.ToString() == "Quixel Megascans" && System.Text.RegularExpressions.Regex.IsMatch(i["id"]?.ToString() ?? "", "^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$")
                        && i["url"]?.ToString() == "https://www.fab.com/listings/" + i["id"])
            .Select(i =>
            {
                var id = i["id"]!.ToString();
                Workspace.LocalFiles.TryGetValue(id, out var local);
                var exists = local != null && (File.Exists(local) || Directory.Exists(local));
                var acquired = Workspace.AcquiredListings.Contains(id);
                return new FabVm
                {
                    Id = id, Title = i["title"]?.ToString() ?? "Fab listing", Url = i["url"]!.ToString(), Preview = i["preview"]?.ToString() ?? "",
                    Kind = string.Join(" · ", new[] { labels.GetValueOrDefault(i["assetType"]?.ToString() ?? "", ""), i["category"]?.ToString() ?? "" }.Where(s => s.Length > 0)),
                    Description = i["description"]?.ToString() ?? "", Formats = string.Join(" · ", (i["formats"] as JsonArray ?? []).Select(f => f?.ToString())),
                    PriceLine = $"{i["priceLabel"]} at last check, {i["priceCheckedAt"]} · the live listing is authoritative",
                    LicenceLine = "Licence: " + (i["license"] is JsonNode l && l.ToString().Length > 0 ? l.ToString() : "unknown — shown on the Fab listing"),
                    AccountLine = "Studio account: " + (acquired ? "marked acquired by you (not verified with Epic)" : i["accountEntitlement"]?.ToString() is { Length: > 0 } a && a != "unknown" ? a : "unknown"),
                    DiskLine = "On disk: " + (local == null ? "not mapped" : exists ? local : "mapped path missing — " + local),
                    AcquiredToggleText = acquired ? "Clear acquired mark" : "Mark acquired on studio account",
                    LocalExists = exists,
                };
            }).ToList();

        var registry = Catalogue.Document("channels.json")?["channels"] as JsonArray ?? [];
        var list = new List<CollectionVm>();
        var seen = new HashSet<string>();
        foreach (var r in registry.OfType<JsonObject>())
        {
            var name = r["name"]?.ToString() ?? r["channel"]?.ToString() ?? "Unnamed collection";
            var id = r["channelId"]?.ToString() ?? r["id"]?.ToString() ?? "";
            var c = channelFacets.FirstOrDefault(f => id.Length > 0 && f.Value == "id:" + id) ?? channelFacets.FirstOrDefault(f => f.Label == name);
            if (c != null) seen.Add(c.Value);
            list.Add(new CollectionVm { Name = name, Status = r["status"]?.ToString() ?? "Pending import", CountText = c != null ? $"{c.Count:N0} indexed assets" : "No imported assets", Key = c?.Value ?? "" });
        }
        foreach (var c in channelFacets.Where(c => !seen.Contains(c.Value)))
            list.Add(new CollectionVm { Name = c.Label, Status = "Previews indexed; completeness not verified", CountText = $"{c.Count:N0} indexed assets", Key = c.Value });
        CollectionList.ItemsSource = list;
    }

    void OnBrowseCollection(object sender, RoutedEventArgs e)
    {
        var key = (string)((FrameworkElement)sender).Tag;
        section = "all";
        foreach (var s in sections) s.IsActive = s.Id == "all";
        RenderSections();
        suppressFilterEvents = true;
        SearchBox.Text = "";
        foreach (var box in new[] { CategoryFilter, SourceCategoryFilter, MaterialFilter, RendererFilter, RoomFilter, ReviewFilter, AvailabilityFilter }) box.SelectedIndex = 0;
        PopulateCategories();
        ChannelFilter.SelectedItem = (ChannelFilter.ItemsSource as List<Facet>)?.FirstOrDefault(f => f.Value == key);
        suppressFilterEvents = false;
        SetView("browse");
    }

    void OnToggleAcquired(object sender, RoutedEventArgs e)
    {
        var id = (string)((FrameworkElement)sender).Tag;
        if (!Workspace.AcquiredListings.Remove(id)) Workspace.AcquiredListings.Add(id);
        Workspace.Save();
        RenderCollections();
    }

    void OnMapLocal(object sender, RoutedEventArgs e)
    {
        var id = (string)((FrameworkElement)sender).Tag;
        var dlg = new OpenFileDialog { Title = "Map the authorised local file for this Fab asset", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return;
        Workspace.LocalFiles[id] = dlg.FileName;
        Workspace.Save();
        RenderCollections();
    }

    void OnOpenLocal(object sender, RoutedEventArgs e)
    {
        var id = (string)((FrameworkElement)sender).Tag;
        if (Workspace.LocalFiles.TryGetValue(id, out var path) && File.Exists(path))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        else MessageBox.Show(this, "The mapped file no longer exists on this PC.", "narrative.models");
    }
}
