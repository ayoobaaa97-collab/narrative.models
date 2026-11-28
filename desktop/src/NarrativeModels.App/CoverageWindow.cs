using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NarrativeModels.App;

/// <summary>Channel coverage as published in channels.json; indexed counts never imply completeness.</summary>
public sealed class CoverageWindow : Window
{
    public CoverageWindow()
    {
        Title = "Channel coverage — narrative.models";
        Width = 720; Height = 700; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("Paper");
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        var stack = new StackPanel { Margin = new Thickness(28, 22, 28, 24) };
        stack.Children.Add(new TextBlock { Text = "COLLECTION STATUS", Style = (Style)Application.Current.FindResource("Eyebrow") });
        stack.Children.Add(new TextBlock { Text = "Channel coverage.", Style = (Style)Application.Current.FindResource("SerifTitle"), FontSize = 36 });
        stack.Children.Add(new TextBlock { Text = "A collection is complete only when the import record explicitly confirms it. Indexed counts do not establish completeness.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
        var doc = Services.Catalogue.Active != null ? Services.Catalogue.Document("channels.json") : null;
        if (doc == null) stack.Children.Add(new TextBlock { Text = "No import registry is available until a catalogue is installed." });
        else
        {
            stack.Children.Add(new TextBlock { Text = $"Updated {doc["updatedAt"]} · {doc["note"]}", Style = (Style)Application.Current.FindResource("Small"), Margin = new Thickness(0, 0, 0, 10) });
            var counts = Services.Catalogue.Channels();
            foreach (var r in (doc["channels"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var name = r["name"]?.ToString() ?? "Unnamed channel";
                var id = r["channelId"]?.ToString() ?? "";
                var c = counts.FirstOrDefault(f => id.Length > 0 && f.Value == "id:" + id) ?? counts.FirstOrDefault(f => f.Label == name);
                var item = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                item.Children.Add(new TextBlock { Inlines = { new System.Windows.Documents.Run(name) { FontWeight = FontWeights.SemiBold }, new System.Windows.Documents.Run($"   {c?.Count ?? 0:N0} indexed assets") { Foreground = Brushes.DimGray } } });
                item.Children.Add(new TextBlock { Text = r["status"]?.ToString() ?? "Pending import", Foreground = (Brush)Application.Current.FindResource("Clay") });
                if (r["notes"] is JsonNode n) item.Children.Add(new TextBlock { Text = n.ToString(), TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.FindResource("Small") });
                stack.Children.Add(item);
            }
        }
        stack.Children.Add(new TextBlock { Text = "Links may require Telegram membership. Availability and usage rights depend on the original source.", Style = (Style)Application.Current.FindResource("Small") });
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
