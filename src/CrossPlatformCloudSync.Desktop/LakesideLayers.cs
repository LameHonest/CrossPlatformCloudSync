using SkiaSharp;

namespace CrossPlatformCloudSync.Desktop;

// Coordinates are pixels of the original 1122 × 1402 illustration.
// Build immutable layers once, so no pixels are read back during animation.
internal sealed class LakesideLayers
{
    public SKImage Background { get; }
    public SKImage Clouds { get; }
    public SKImage RightBank { get; }
    public SKImage Wisp { get; }

    public static readonly (int X, int Y, int Radius)[] Stars =
    [
        (403,22,3), (461,30,3), (529,32,15), (605,34,2), (627,58,4), (566,82,5),
        (495,91,3), (544,115,3), (544,153,3), (528,212,2), (696,166,6),
        (741,29,5), (777,42,6), (751,122,3), (826,99,3), (868,69,2),
        (870,23,3), (930,45,6), (965,20,6), (1055,49,6), (1056,14,2)
    ];

    public LakesideLayers()
    {
        using var stream = typeof(LakesideLayers).Assembly.GetManifestResourceStream("CrossPlatformCloudSync.Desktop.Assets.Lakeside.png")!;
        using var source = SKBitmap.Decode(stream);
        if (source.Width != 1122 || source.Height != 1402) throw new InvalidDataException("Unexpected landscape dimensions.");
        foreach (var (x, y, radius) in Stars)
        {
            int r = radius + 2;
            for (int col = x - r; col <= x + r; col++)
                RestoreSky(source, col, y - r, y + r);
        }
        Wisp = SeparateWisp(source);
        RestoreWindow(source);
        Background = SKImage.FromBitmap(source);
        Clouds = CloudLayer(source, false);
        RightBank = CloudLayer(source, true);
    }

    static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t),
        (byte)(a.Green + (b.Green - a.Green) * t),
        (byte)(a.Blue + (b.Blue - a.Blue) * t));

    static void RestoreSky(SKBitmap source, int x, int top, int bottom)
    {
        var a = source.GetPixel(x, top);
        var b = source.GetPixel(x, bottom);
        for (int y = top + 1; y < bottom; y++)
            source.SetPixel(x, y, Mix(a, b, (y - top) / (float)(bottom - top)));
    }

    static SKImage SeparateWisp(SKBitmap source)
    {
        using var wisp = new SKBitmap(140, 24);
        wisp.Erase(SKColors.Transparent);
        for (int x = 0; x < wisp.Width; x++)
        {
            int col = x + 478;
            var top = source.GetPixel(col, 235);
            var bottom = source.GetPixel(col, 259);
            for (int y = 0; y < wisp.Height; y++)
            {
                var color = source.GetPixel(col, 235 + y);
                int contrast = color.Red - Mix(top, bottom, y / 24f).Red;
                wisp.SetPixel(x, y, color.WithAlpha((byte)Math.Clamp((contrast - 7) * 5, 0, 255)));
            }
            RestoreSky(source, col, 235, 259);
        }
        return SKImage.FromBitmap(wisp);
    }

    static SKImage CloudLayer(SKBitmap source, bool right)
    {
        // Mirror a narrow strip outside the window to give the cloud banks room to drift.
        using var bitmap = new SKBitmap(1122, 445);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var sky = SKImage.FromBitmap(source);
        canvas.DrawImage(sky, 0, 0);
        canvas.Save();
        canvas.Scale(-1, 1);
        canvas.ClipRect(new SKRect(-36, 0, 0, 445));
        canvas.DrawImage(sky, -72, 0);
        canvas.Restore();
        canvas.Save();
        canvas.Scale(-1, 1);
        canvas.ClipRect(new SKRect(-1122, 0, -1089, 445));
        canvas.DrawImage(sky, -2178, 0);
        canvas.Restore();
        using var mask = new SKPaint { BlendMode = SKBlendMode.DstIn };
        void Fade(SKPoint start, SKPoint end)
        {
            using var gradient = SKShader.CreateLinearGradient(start, end, [SKColors.White, SKColors.Transparent], SKShaderTileMode.Clamp);
            mask.Shader = gradient;
            canvas.DrawRect(SKRect.Create(1122, 445), mask);
        }
        Fade(new SKPoint(0, 428), new SKPoint(0, 445));
        if (right) Fade(new SKPoint(568, 0), new SKPoint(518, 0));
        return SKImage.FromBitmap(bitmap);
    }

    // The original plume is baked into the illustration. Sample the neighbouring
    // lake, trees and sill on the same scanline to uncover the view behind it.
    static void RestoreWindow(SKBitmap source)
    {
        ReadOnlySpan<(int Y, int X, int Radius)> path =
        [
            (832,708,7), (854,715,8), (865,701,11), (875,691,10), (886,695,11),
            (895,711,14), (903,719,11), (915,712,14), (925,701,21), (934,684,18),
            (946,679,14), (957,692,16), (965,699,11), (977,695,10), (983,693,9)
        ];
        for (int i = 1; i < path.Length; i++)
        {
            var a = path[i - 1];
            var b = path[i];
            for (int y = a.Y; y < b.Y; y++)
            {
                float t = (y - a.Y) / (float)(b.Y - a.Y);
                int mid = a.X + (int)MathF.Round((b.X - a.X) * t);
                int radius = a.Radius + (int)MathF.Round((b.Radius - a.Radius) * t);
                for (int x = mid - radius; x <= mid + radius; x++)
                {
                    float weight = Math.Clamp((radius - Math.Abs(x - mid)) / 3f, 0, 1);
                    var behind = source.GetPixel(x - (y < 891 ? 48 : 65), y);
                    source.SetPixel(x, y, Mix(source.GetPixel(x, y), behind, weight));
                }
            }
        }
        for (int y = 940; y <= 953; y++)
            for (int x = 707; x <= 719; x++)
                source.SetPixel(x, y, source.GetPixel(x + 36, y));
    }
}
