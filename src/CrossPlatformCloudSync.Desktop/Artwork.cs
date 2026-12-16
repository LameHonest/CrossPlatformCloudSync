using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Controls.Shapes;
using ShapePath = Avalonia.Controls.Shapes.Path;
using SkiaSharp;

namespace CrossPlatformCloudSync.Desktop;

internal static class Artwork
{
    // The same cloud silhouette and opposing sync arrows are used at every size.
    const string Shape = "M8.1 25A8.1 8.1 0 0 1 7.2 8.85A10.9 10.9 0 0 1 28.3 9.45A7.8 7.8 0 1 1 29.2 25Z";
    const string Arrows = "M10 11H21V8L27 12.25L21 16.5V13.5H10Z M27 18H16V15L10 19.25L16 23.5V20.5H27Z";
    public static Control Lakeside() => new LakesideView();

    public static WindowIcon Icon()
    {
        using var stream = new MemoryStream(RenderIcon(128));
        return new WindowIcon(stream);
    }

    public static byte[] RenderIcon(int size)
    {
        using var surface = SKSurface.Create(new SKImageInfo(size, size));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(size / 128f);
        using var pen = new SKPaint { IsAntialias = true, Color = SKColor.Parse("#101522") };
        canvas.DrawRoundRect(new SKRect(2, 2, 126, 126), 29, 29, pen);
        canvas.Translate(10, 26);
        canvas.Scale(2.92f);
        using var cloud = SKPath.ParseSvgPathData(Shape);
        using var arrows = SKPath.ParseSvgPathData(Arrows);
        pen.Color = SKColor.Parse("#62E1CE");
        canvas.DrawPath(cloud, pen);
        pen.Color = SKColor.Parse("#101522");
        canvas.DrawPath(arrows, pen);
        using var image = surface.Snapshot();
        using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
        return bytes.ToArray();
    }

    static ShapePath Solid(string data, string color) => new() { Data = Geometry.Parse(data), Fill = Brush.Parse(color) };
    public static Control Brand() => new Canvas
    {
        Width = 37,
        Height = 26,
        VerticalAlignment = VerticalAlignment.Center,
        Children = { Solid(Shape, "#62E1CE"), Solid(Arrows, "#101522") }
    };
    public static Control Google() => new Viewbox
    {
        Width = 21,
        Height = 21,
        Child = new Canvas
        {
            Width = 24,
            Height = 24,
            Children = {
                Solid("M23.5 12.3 Q23.5 11 23.3 10H12V14.5H18.45Q17.95 16.6 16.1 17.9L19.95 20.85Q23.5 17.7 23.5 12.3Z","#4285F4"),
                Solid("M12 24Q16.85 24 19.95 20.85L16.1 17.9Q14.5 19.2 12 19.2Q6.9 19.2 5.1 14.3L1.25 17.25Q4.6 24 12 24Z","#34A853"),
                Solid("M5.1 14.3Q4.35 12 5.1 9.7L1.25 6.75Q-1.25 12 1.25 17.25Z","#FBBC05"),
                Solid("M12 4.8Q14.9 4.8 17 6.75L20.45 3.3Q17.1 0 12 0Q4.6 0 1.25 6.75L5.1 9.7Q6.9 4.8 12 4.8Z","#EA4335")
            }
        }
    };

    public static Control Glyph(string key, IBrush brush, double size = 18)
    {
        string data = key switch
        {
            "Library" => "M3 7V5Q3 4 4 4H10L12 7H20Q21 7 21 8V18Q21 20 19 20H5Q3 20 3 18Z M3 10H21",
            "History" or "Activity" => "M3 5V10H8 M3 10A9 9 0 1 1 4.6 17 M12 7V12L15.5 14",
            "Backups" or "ChooseBackup" => "M3 4H21V9H3Z M5 9V20H19V9 M10 13H14",
            "Settings" => "M10 2H14L15 5L17 6L20 5.5L22 9L20 11V13L22 15L20 18.5L17 18L15 19L14 22H10L9 19L7 18L4 18.5L2 15L4 13V11L2 9L4 5.5L7 6L9 5Z M15.3 12A3.3 3.3 0 1 1 8.7 12A3.3 3.3 0 1 1 15.3 12",
            "Check" => "M4 12L9.5 17.5L20 6.5",
            "Add" => "M12 4V20M4 12H20",
            "All" or "Sync" or "Retry" => "M3.4 9A9 9 0 0 1 19 6.3L21 9M21 4V9H16M20.6 15A9 9 0 0 1 5 17.7L3 15M3 20V15H8",
            "Search" => "M17.3 10.4A6.9 6.9 0 1 1 3.5 10.4A6.9 6.9 0 1 1 17.3 10.4 M15.6 15.6L21 21",
            "Device" or "LocalCopy" => "M3 4H21V17H3Z M12 17V20M8 20H16",
            "Privacy" or "Protect" or "Security" => "M12 2L20 5V11Q20 18 12 22Q4 18 4 11V5Z M8.5 12L11 14.5L15.8 9.5",
            "Drive" or "CloudCopy" or "Unbound" => "M6.7 18.5A4.75 4.75 0 0 1 6 9.1A6.4 6.4 0 0 1 18.5 10.4A4.1 4.1 0 0 1 18 18.5Z",
            "Synced" => "M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12 M7.8 12.1L10.8 15.1L16.6 9.2",
            "Pause" or "Paused" => "M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12 M9.7 9V15 M14.3 9V15",
            "Resume" => "M7 4L20 12L7 20Z",
            "More" or "AppMenu" or "MoreTools" => "M4 12H4.05M12 12H12.05M20 12H20.05",
            "Exit" or "Logout" => "M10 3H4V21H10 M10 12H21 M16 7L21 12L16 17",
            "Close" => "M6 6L18 18 M6 18L18 6",
            "OpenLog" => "M6 3H15L19 7V21H6Z M14 3V8H19 M9 12H16 M9 16H14",
            "Compare" or "Resolve" => "M8 4L3 9L8 14M3 9H18M16 10L21 15L16 20M21 15H6",
            "Cleanup" or "Trash" => "M3 6H21M9 6V3H15V6M5 6L6.5 21H17.5L19 6M10 10V17M14 10V17",
            "Unbind" => "M8 16L5 19M4 13H1M11 20V23M10 14L14 10 M14 5L16 3A3.5 3.5 0 0 1 21 8L18 11M6 13L3 16A3.5 3.5 0 0 0 8 21L11 18",
            "Exclusions" => "M3 6H21 M6 12H18 M10 18H14",
            "Export" or "Restore" => "M12 3V15 M7 10L12 15L17 10 M4 15V20H20V15",
            "Info" => "M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12M12 11V16M12 7.5V7.7",
            "Alert" => "M12 3L22 20H2Z M12 9V13 M12 16V16.2",
            "Chevron" => "M9 5L16 12L9 19",
            "Queued" or "Waiting" => "M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12 M12 7V12L15.5 14",
            _ => "M3 5H10L12 8H21V19H3Z M3 10H21"
        };
        var path = new ShapePath
        {
            Data = Geometry.Parse(data),
            Stroke = brush,
            StrokeThickness = key is "More" or "MoreTools" or "AppMenu" ? 3.8 : 1.85,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round
        };
        return new Viewbox
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 24, Height = 24, Children = { path } }
        };
    }

    static readonly (string Background, string Tab, string Face)[] FolderColors =
    [
        ("#322536","#C66587","#FF9CB6"),
        ("#202D4C","#6088E6","#A4C2FF"),
        ("#372F25","#D18B44","#FFD191"),
        ("#163537","#37B4A4","#82E4D1"),
        ("#2C2642","#9877DF","#C4A7FF"),
        ("#172F44","#5BAAD1","#90D9FF")
    ];

    public static Control Badge(Guid id)
    {
        var (bg, tab, face) = FolderColors[id.ToByteArray()[0] % FolderColors.Length];
        var folder = new Canvas
        {
            Width = 26,
            Height = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Solid("M1 18V4Q1 1.5 4 1.5H10L13 5H22Q25 5 25 8V18Z", tab),
                Solid("M3 6.5H23V13H3Z", "#DFEBFD"),
                Solid("M0 10Q0 8 2.5 8H23.5Q26 8 26 10L25 18Q24.8 20.5 22 20.5H4Q1.2 20.5 1 18Z", face)
            }
        };
        return new Border { Width = 46, Height = 46, CornerRadius = new(11), Background = Brush.Parse(bg), Child = folder, VerticalAlignment = VerticalAlignment.Center };
    }
}
