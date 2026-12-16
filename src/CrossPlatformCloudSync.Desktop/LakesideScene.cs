using SkiaSharp;

namespace CrossPlatformCloudSync.Desktop;

internal static class LakesideScene
{
    internal const int Period = 24;
    static readonly Lazy<LakesideLayers> Layers = new(() => new());
    static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear);
    const float Turn = MathF.Tau;

    internal static void Draw(SKCanvas canvas, float width, float height, double seconds)
    {
        var scene = Layers.Value;
        float time = (float)(seconds % Period) / Period;
        float scale = Math.Max(width / scene.Background.Width, height / scene.Background.Height);
        using var state = new SKAutoCanvasRestore(canvas);
        canvas.ClipRect(SKRect.Create(width, height));
        canvas.Translate((width - scene.Background.Width * scale) / 2, (height - scene.Background.Height * scale) / 2);
        canvas.Scale(scale);
        canvas.DrawImage(scene.Background, 0, 0, Sampling);
        using var paint = new SKPaint { IsAntialias = false };
        Sky(canvas, scene, paint, time);
        Water(canvas, paint, time);
        Steam(canvas, paint, time);
    }

    static float Cycle(float x) => x - MathF.Floor(x);
    static float Wave(float x) => MathF.Sin(Turn * x);
    static float Pulse(float x) => .5f + .5f * Wave(x);

    static void Sky(SKCanvas canvas, LakesideLayers scene, SKPaint paint, float time)
    {
        using var clip = new SKAutoCanvasRestore(canvas);
        canvas.ClipRect(new SKRect(32, 0, 1093, 445));
        canvas.DrawImage(scene.Clouds, 26 * Wave(time), 0, Sampling);
        canvas.DrawImage(scene.RightBank, 23 * Wave(time + .31f), 0, Sampling);

        // Distant wisps cross the opening in one direction and disappear into the banks.
        for (int i = 0; i < 2; i++)
        {
            float age = Cycle(time * (i == 1 ? 2 : 1) + .32f + i * .37f);
            float x = i == 0 ? 360 + age * 320 : 465 + age * 305;
            float y = i == 0 ? 235 : 128;
            float size = i == 0 ? 1 : .6f;
            float fade = Math.Min(1, Math.Min(age, 1 - age) * 5);
            paint.Color = SKColors.White.WithAlpha((byte)(fade * (i == 0 ? 248 : 123)));
            canvas.DrawImage(scene.Wisp, SKRect.Create(x, y, 140 * size, 24 * size), Sampling, paint);
        }

        int index = 0;
        foreach (var (x, y, radius) in LakesideLayers.Stars)
        {
            float light = Pulse(time * (4 + index % 5) + index * .38197f);
            Star(canvas, paint, x, y, radius, .27f + light * .73f);
            index++;
        }
        float flight = Cycle(time - .17f);
        if (flight < .065f)
        {
            float position = flight / .065f;
            float fade = MathF.Sin(position * MathF.PI);
            for (int i = 0; i < 18; i++)
            {
                var x = MathF.Round(806 - 222 * position + i * 3);
                var y = MathF.Round(49 + 112 * position - i * 1.5f);
                paint.Color = new SKColor(235, 223, 255, (byte)(fade * (215 - 12 * i)));
                canvas.DrawRect(x, y, 4, i == 0 ? 4 : 2, paint);
            }
        }
    }

    static void Star(SKCanvas canvas, SKPaint paint, float x, float y, float radius, float light)
    {
        float r = MathF.Max(1, MathF.Round(radius * (.45f + .55f * light)));
        paint.Color = new SKColor(179, 227, 255, (byte)(light * 51));
        canvas.DrawRect(x - r * .48f, y - r * .48f, r, r, paint);
        paint.Color = new SKColor(238, 247, 255, (byte)(light * 253));
        canvas.DrawRect(x - r, y - 1, r * 2, 2, paint);
        canvas.DrawRect(x - 1, y - r, 2, r * 2, paint);
        if (r >= 4) canvas.DrawRect(x - 2, y - 2, 4, 4, paint);
    }

    static void Water(SKCanvas canvas, SKPaint paint, float time)
    {
        // Horizontal glints get longer towards the near shore.
        for (int i = 0; i < 84; i++)
        {
            bool warm = i < 46;
            float depth = Cycle(.618034f * i);
            float age = Cycle(time * (7 + i % 6) + .413f * i);
            float brightness = MathF.Sin(MathF.PI * age);
            float spread = Wave(i * .291f);
            float x = warm ? 555 + (15 + 48 * depth) * spread : 548 + 168 * spread;
            float y = (warm ? 692 : 726) + depth * (warm ? 153 : 91);
            float length = (8 + 24 * depth) * brightness;
            byte alpha = (byte)((warm ? 202 : 129) * brightness * brightness);
            paint.Color = warm ? new SKColor(255, 250, 176, alpha) : new SKColor(125, 244, 255, alpha);
            canvas.DrawRect(MathF.Round(x + 18 * age - length / 2), MathF.Round(y + 3 * age), length, 2 + depth, paint);
            if (i % 13 == 1 && brightness > .82f)
                Star(canvas, paint, x + 18 * age, y + 3 * age, 5, (brightness - .82f) / .18f);
        }
    }

    static void Steam(SKCanvas canvas, SKPaint paint, float time)
    {
        // Each parcel follows the motion at its emission time. Drift and diffusion
        // grow with height, while the base stays fixed at the coffee surface.
        for (int strand = 0; strand < 2; strand++)
        {
            for (int row = 0; row < 52; row++)
            {
                float height = row / 52f;
                float age = height * 1.23f;
                float phase = time * 6 - age + strand * .19f;
                float curl = Wave(phase) + .36f * Wave(phase * 2 - .08f);
                float drift = height * (7 * Wave(time * 3 - height * .23f) + 9);
                float center = 693 + strand * 4 + (4 + 22 * height) * curl + drift;
                float width = (6 + 15 * height + 5 * Pulse(phase * 2)) * (strand == 0 ? 1 : .62f);
                float opacity = (1 - height * height) * (.56f + .44f * Pulse(time * 8 - 1.8f * age + strand * .37f));
                float x = 2 * MathF.Round((center - width / 2) / 2);
                float y = 989 - 3 * row;
                paint.Color = new SKColor(255, 196, 172, (byte)(opacity * (strand == 0 ? 114 : 55)));
                canvas.DrawRect(x, y, width, 3, paint);
                paint.Color = new SKColor(255, 227, 202, (byte)(opacity * (strand == 0 ? 65 : 28)));
                canvas.DrawRect(x + 2, y, width * .42f, 3, paint);
            }
        }
    }
}
