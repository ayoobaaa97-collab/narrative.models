using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NarrativeModels.Core;

namespace NarrativeModels.App;

/// <summary>
/// Lazily loads a preview through the bounded HTTPS thumbnail cache. Aspect ratio is preserved; an unavailable
/// preview shows an honest placeholder instead of a substitute image.
/// </summary>
public sealed class PreviewImage : Grid
{
    public static readonly DependencyProperty ReferenceProperty = DependencyProperty.Register(nameof(Reference), typeof(string), typeof(PreviewImage),
        new PropertyMetadata("", (d, _) => ((PreviewImage)d).Load()));
    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.Register(nameof(DecodeWidth), typeof(int), typeof(PreviewImage), new PropertyMetadata(420));
    public static readonly DependencyProperty StretchProperty = DependencyProperty.Register(nameof(Stretch), typeof(Stretch), typeof(PreviewImage),
        new PropertyMetadata(Stretch.UniformToFill, (d, e) => ((PreviewImage)d).image.Stretch = (Stretch)e.NewValue));

    public string Reference { get => (string)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public int DecodeWidth { get => (int)GetValue(DecodeWidthProperty); set => SetValue(DecodeWidthProperty, value); }
    public Stretch Stretch { get => (Stretch)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

    readonly Image image = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock label = new() { Foreground = new SolidColorBrush(Color.FromRgb(0x62, 0x59, 0x4e)), FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) };
    CancellationTokenSource? cts;
    int version;

    public PreviewImage()
    {
        Background = new SolidColorBrush(Color.FromRgb(0xEA, 0xE4, 0xD8));
        ClipToBounds = true;
        Children.Add(label);
        Children.Add(image);
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        Unloaded += (_, _) => cts?.Cancel();
    }

    async void Load()
    {
        cts?.Cancel();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        var my = ++version;
        image.Source = null;
        var reference = Reference ?? "";
        if (reference.Length == 0) { label.Text = "Preview unavailable"; return; }
        label.Text = "Loading preview…";
        try
        {
            var cached = Services.Thumbs.CachedPath(reference);
            var (path, state) = cached != null ? (cached, PreviewState.Cached) : await Services.Thumbs.GetAsync(reference, token);
            if (my != version) return;
            if (path == null)
            {
                label.Text = state switch
                {
                    PreviewState.Offline => "Preview not cached · offline",
                    PreviewState.Blocked => "Preview host not allowed",
                    _ => "Preview unavailable at source",
                };
                return;
            }
            var decodeWidth = DecodeWidth;
            var bmp = await Task.Run(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                b.UriSource = new Uri(path);
                if (decodeWidth > 0) b.DecodePixelWidth = decodeWidth;
                b.EndInit();
                b.Freeze();
                return b;
            }, token);
            if (my == version) { image.Source = bmp; label.Text = ""; }
        }
        catch (OperationCanceledException) { }
        catch { if (my == version) label.Text = "Preview could not be decoded"; }
    }
}
