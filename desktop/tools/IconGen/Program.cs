// Renders the shipped narrative.models mark (dist/narrative-models-mark.svg via Brand.xaml) into a multi-resolution
// Windows icon (16, 24, 32, 48, 64, 256 px, PNG-encoded entries) plus preview PNGs for review.
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

if (args.Length < 2) { Console.Error.WriteLine("Usage: IconGen <Brand.xaml> <out.ico> [previewDir]"); return 1; }
var thread = new Thread(() =>
{
    var dict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(args[0]));
    var mark = (DrawingImage)dict["MarkImage"];
    var sizes = new[] { 16, 24, 32, 48, 64, 256 };
    var pngs = new List<byte[]>();
    foreach (var size in sizes)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(mark, new Rect(0, 0, size, size));
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        RenderOptions.SetEdgeMode(visual, EdgeMode.Unspecified);
        bmp.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        pngs.Add(ms.ToArray());
        if (args.Length > 2) { Directory.CreateDirectory(args[2]); File.WriteAllBytes(Path.Combine(args[2], $"icon-{size}.png"), ms.ToArray()); }
    }
    using var outFile = File.Create(args[1]);
    using var w = new BinaryWriter(outFile);
    w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
        w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
        w.Write(pngs[i].Length); w.Write(offset);
        offset += pngs[i].Length;
    }
    foreach (var p in pngs) w.Write(p);
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start(); thread.Join();
Console.WriteLine("Icon written: " + args[1]);
return 0;
