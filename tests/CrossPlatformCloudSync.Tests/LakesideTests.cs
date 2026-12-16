using CrossPlatformCloudSync.Desktop;
using SkiaSharp;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Unit")]
public sealed class LakesideTests
{
    static SKBitmap Frame(double seconds)
    {
        var image = new SKBitmap(561, 701);
        using var canvas = new SKCanvas(image);
        LakesideScene.Draw(canvas, image.Width, image.Height, seconds);
        return image;
    }

    static int Changes(SKBitmap a, SKBitmap b, int x, int y, int width, int height)
    {
        int changed = 0;
        for (int row = y; row < y + height; row++)
            for (int col = x; col < x + width; col++)
                if (a.GetPixel(col, row) != b.GetPixel(col, row)) changed++;
        return changed;
    }

    [Fact]
    public void CloudsWaterAndSteamMoveButTheDeskAndHorizonStayFixed()
    {
        using var first = Frame(0);
        using var next = Frame(5.5);
        Assert.True(Changes(first, next, 40, 20, 450, 155) > 8000);
        Assert.True(Changes(first, next, 215, 345, 120, 60) > 75);
        Assert.True(Changes(first, next, 320, 433, 58, 55) > 100);
        Assert.Equal(0, Changes(first, next, 0, 225, 561, 116));
        Assert.Equal(0, Changes(first, next, 0, 498, 561, 203));
        Assert.Equal(0, Changes(first, next, 0, 0, 14, 701));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4.75)]
    [InlineData(23.9375)]
    public void LoopIsDeterministicAcrossMultiplePeriods(double seconds)
    {
        using var a = Frame(seconds);
        using var b = Frame(seconds + 17 * LakesideScene.Period);
        Assert.True(a.GetPixelSpan().SequenceEqual(b.GetPixelSpan()));
    }

    [Fact]
    public void AtTheLoopBoundaryTheCloudsDoNotJumpBack()
    {
        using var last = Frame(LakesideScene.Period - .05);
        using var start = Frame(0);
        using var far = Frame(6);
        // A fractional-pixel translation changes most pixels under bilinear sampling.
        // Compare the magnitude of the colour difference, not just the number of pixels.
        static long Difference(SKBitmap image, SKBitmap reference)
        {
            var a = image.GetPixelSpan();
            var b = reference.GetPixelSpan();
            long total = 0;
            for (int i = 0; i < 200 * image.RowBytes; i++) total += Math.Abs(a[i] - b[i]);
            return total;
        }
        long jump = Difference(last, start);
        long movement = Difference(far, start);
        Assert.True(jump < movement / 8, $"Boundary delta {jump}, quarter-loop delta {movement}");
    }
}
