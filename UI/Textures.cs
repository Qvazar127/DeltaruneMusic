using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using System.Windows.Media.Imaging;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private void LoadTextures()
    {
        string[] fills = { "canvas", "chrome", "sidebar", "field", "highlight", "line",
            "rail", "wave", "unplayed", "meter", "scroll", "divider" };
        foreach (string name in new[] { "panel", "input", "wordlogo", "musiclogo", "music", "folder", "tools", "search", "capture", "play", "pause",
            "check", "arrow", "down", "thumb", "save", "close", "minimize", "heart",
            "speaker", "activate", "stop", "gold-normal", "gold-hover", "gold-pressed",
            "slate-normal", "slate-hover", "slate-pressed" }.Concat(fills))
        {
            bool panel = name.Contains('-') || name is "panel" or "input";
            bool fill = fills.Contains(name);
            var uri = new Uri($"/DeltaruneMusic;component/Textures/{name}.png", UriKind.Relative);
            using var stream = Application.GetResourceStream(uri).Stream;
            var bitmap = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad).Frames[0];
            bitmap.Freeze();
            string key = "png-" + name;
            if (fill)
            {
                var brush = new ImageBrush(bitmap) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, 8, 8) };
                brush.Freeze();
                Resources[key] = brush;
            }
            else if (!panel) Resources[key] = bitmap;
            else
            {
                var parts = new BitmapSource[9];
                for (int i = 0; i < parts.Length; i++)
                {
                    var piece = new CroppedBitmap(bitmap, new Int32Rect(i % 3 * 4, i / 3 * 4, 4, 4));
                    piece.Freeze();
                    parts[i] = piece;
                }
                Resources[key] = parts;
            }
        }
    }
}

public sealed class TextureBorder : Border
{
    public static readonly DependencyProperty TilesProperty = DependencyProperty.Register(
        nameof(Tiles), typeof(BitmapSource[]), typeof(TextureBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public BitmapSource[]? Tiles
    {
        get => (BitmapSource[]?)GetValue(TilesProperty);
        set => SetValue(TilesProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Tiles is not { Length: 9 } parts || ActualWidth < 8 || ActualHeight < 8)
        {
            base.OnRender(dc);
            return;
        }
        double inset = Name == "Tiles" ? Math.Min(8, Math.Min(ActualWidth, ActualHeight) / 2) : 4;
        Span<double> x = stackalloc double[] { 0, inset, ActualWidth - inset, ActualWidth };
        Span<double> y = stackalloc double[] { 0, inset, ActualHeight - inset, ActualHeight };
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
            dc.DrawImage(parts[row * 3 + col], new Rect(x[col], y[row], x[col+1]-x[col], y[row+1]-y[row]));
    }
}
