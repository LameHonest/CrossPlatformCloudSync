using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using System.Diagnostics;

namespace CrossPlatformCloudSync.Desktop;

internal sealed class LakesideView : Control
{
    // Rebuilding a page or crossing a layout breakpoint should not restart the loop.
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
    Window? owner;
    internal bool IsTimerRunning => timer.IsEnabled;

    public LakesideView()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        timer.Tick += (_, _) => InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        owner = TopLevel.GetTopLevel(this) as Window;
        if (owner != null) owner.PropertyChanged += WindowChanged;
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        timer.Stop();
        if (owner != null) owner.PropertyChanged -= WindowChanged;
        owner = null;
        base.OnDetachedFromVisualTree(e);
    }

    void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == IsVisibleProperty) UpdateTimer();
    }

    void UpdateTimer()
    {
        if (owner is { IsVisible: true, WindowState: not WindowState.Minimized } && IsEffectivelyVisible)
            timer.Start();
        else timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        context.Custom(new Frame(new Rect(Bounds.Size), Clock.Elapsed.TotalSeconds));
    }

    sealed class Frame(Rect bounds, double seconds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null) return;
            using var lease = feature.Lease();
            LakesideScene.Draw(lease.SkCanvas, (float)bounds.Width, (float)bounds.Height, seconds);
        }
    }
}
