using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DeltaruneMusic;

internal sealed class RegionPicker : Window
{
    private readonly BitmapSource frame;
    private readonly Canvas canvas;
    private readonly Rectangle outline;
    private readonly TextBlock hint;
    private readonly Func<string, string> text;
    private Point? dragStart;
    private Rect area;

    public Pattern? Result { get; private set; }

    public RegionPicker(BitmapSource frame, string title, Func<string, string> text, Window owner)
    {
        this.frame = frame;
        this.text = text;
        Owner = owner;
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Background = (Brush)owner.FindResource("Panel");
        Foreground = (Brush)owner.FindResource("Ink");

        double scale = Math.Min(1, Math.Min((SystemParameters.WorkArea.Width - 100) / frame.PixelWidth,
                                            (SystemParameters.WorkArea.Height - 170) / frame.PixelHeight));
        canvas = new Canvas { Width = frame.PixelWidth * scale, Height = frame.PixelHeight * scale,
            Background = Brushes.Black, Cursor = Cursors.Cross, ClipToBounds = true };
        var image = new Image { Source = frame, Width = canvas.Width, Height = canvas.Height,
            Stretch = Stretch.Fill, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        canvas.Children.Add(image);
        outline = new Rectangle
        {
            Stroke = (Brush)owner.FindResource("Accent"), StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(36, 80, 230, 208)), IsHitTestVisible = false
        };
        canvas.Children.Add(outline);
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            dragStart = Clamp(e.GetPosition(canvas));
            canvas.CaptureMouse();
            Draw(dragStart.Value);
        };
        canvas.MouseMove += (_, e) =>
        {
            if (dragStart.HasValue)
                Draw(Clamp(e.GetPosition(canvas)));
        };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (!dragStart.HasValue)
                return;
            Draw(Clamp(e.GetPosition(canvas)));
            dragStart = null;
            canvas.ReleaseMouseCapture();
        };

        hint = new TextBlock { Text = text("RegionHint"),
            Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap, Width = 380 };
        var save = new Button { Content = text("RegionSave"), Padding = new Thickness(14, 7, 14, 7), IsDefault = true };
        save.Click += (_, _) => SaveSelection();
        var cancel = new Button { Content = text("Cancel"), IsCancel = true, Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(14, 7, 14, 7) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        actions.Children.Add(save);
        actions.Children.Add(cancel);
        var layout = new StackPanel { Margin = new Thickness(15) };
        layout.Children.Add(hint);
        layout.Children.Add(canvas);
        layout.Children.Add(actions);
        Content = layout;
    }

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, canvas.Width), Math.Clamp(p.Y, 0, canvas.Height));

    private void Draw(Point end)
    {
        area = new Rect(dragStart!.Value, end);
        Canvas.SetLeft(outline, area.X);
        Canvas.SetTop(outline, area.Y);
        outline.Width = area.Width;
        outline.Height = area.Height;
    }

    private void SaveSelection()
    {
        int left = (int)Math.Floor(area.Left * frame.PixelWidth / canvas.Width);
        int top = (int)Math.Floor(area.Top * frame.PixelHeight / canvas.Height);
        int right = Math.Min(frame.PixelWidth, (int)Math.Ceiling(area.Right * frame.PixelWidth / canvas.Width));
        int bottom = Math.Min(frame.PixelHeight, (int)Math.Ceiling(area.Bottom * frame.PixelHeight / canvas.Height));
        var box = new PixelBox(left, top, right - left, bottom - top);
        var region = Region.From(box, frame.PixelWidth, frame.PixelHeight);
        if (box.Width < 8 || box.Height < 4 || !region.Valid)
        {
            hint.Text = text("RegionSize");
            return;
        }

        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
        byte[] pixels = new byte[box.Width * box.Height * 4];
        converted.CopyPixels(new Int32Rect(box.X, box.Y, box.Width, box.Height), pixels, box.Width * 4, 0);
        int width = Math.Min(box.Width, Pattern.MaxWidth);
        int height = Math.Min(box.Height, Pattern.MaxHeight);
        byte[] sample = new byte[width * height];
        Pattern.Sample(pixels, box.Width * 4, box.Width, box.Height, sample, width, height);
        if (!Pattern.HasContrast(sample))
        {
            hint.Text = text("RegionContrast");
            return;
        }

        Result = new Pattern(region, width, height, sample);
        DialogResult = true;
    }
}

