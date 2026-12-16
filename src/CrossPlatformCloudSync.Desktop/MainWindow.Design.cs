using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

public sealed partial class MainWindow
{
    static readonly IBrush Surface = Brush.Parse("#101522"), Rail = Brush.Parse("#0C101A"), PanelColor = Brush.Parse("#181F2E"),
        Ink = Brush.Parse("#F3F6FF"), Muted = Brush.Parse("#A6B1C7"), Subtle = Brush.Parse("#96A3BA"),
        LineColor = Brush.Parse("#293245"), Mint = Brush.Parse("#62E1CE"), Good = Brush.Parse("#65E4BC"),
        Alert = Brush.Parse("#FFBD78"), Danger = Brush.Parse("#FF959F"), Sky = Brush.Parse("#A1BCFF");
    static StackPanel Stack(double gap = 10) => new() { Spacing = gap };
    static StackPanel Across(double gap, params Control[] items)
    {
        var box = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) box.Children.Add(item);
        return box;
    }
    static TextBlock Text(string value, double size = 14, IBrush? color = null, bool bold = false) => new()
    {
        Text = value,
        FontSize = size,
        Foreground = color ?? Ink,
        FontWeight = size >= 24 ? FontWeight.Bold : bold ? FontWeight.SemiBold : FontWeight.Normal,
        LetterSpacing = size >= 24 ? -size * .032 : 0,
        // Preserve the font's native ascent and descent for headings, including g, p and y.
        LineHeight = size >= 20 ? double.NaN : size * 1.45,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    static TextBlock CenteredText(string value, double size, IBrush color, bool bold = false)
    {
        var text = Text(value, size, color, bold);
        text.TextAlignment = TextAlignment.Center;
        return text;
    }
    static TextBlock Caption(string key) => Text(T(key), 13, Muted, true);
    static TextBlock Hint(string key) => Text(T(key), 13, Muted);
    static TextBlock Short(string value, double size, IBrush? color = null, bool bold = false)
    {
        var text = Text(value, size, color, bold);
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(text, value);
        return text;
    }
    static Grid Layout(string tracks, bool columns, params Control[] items)
    {
        var panel = new Grid();
        if (columns) panel.ColumnDefinitions = new ColumnDefinitions(tracks);
        else panel.RowDefinitions = new RowDefinitions(tracks);
        for (var i = 0; i < items.Length; i++)
        {
            if (columns) Grid.SetColumn(items[i], i);
            else Grid.SetRow(items[i], i);
            panel.Children.Add(items[i]);
        }
        return panel;
    }
    static Grid Columns(string tracks, params Control[] items) => Layout(tracks, true, items);
    static Grid Rows(string tracks, params Control[] items) => Layout(tracks, false, items);
    // Rearrange existing controls without losing keyboard focus, typed values or the selected version.
    static Grid ResponsivePair(Control first, Control second, string tracks, double threshold, double gap = 12)
    {
        var pair = new Grid { ColumnDefinitions = new(tracks), RowDefinitions = new("Auto,Auto"), Children = { first, second } };
        void ArrangePair(bool stacked)
        {
            Grid.SetColumnSpan(first, stacked ? 2 : 1);
            Grid.SetColumn(second, stacked ? 0 : 1);
            Grid.SetColumnSpan(second, stacked ? 2 : 1);
            Grid.SetRow(second, stacked ? 1 : 0);
            first.Margin = stacked ? new(0, 0, 0, 10) : new(0, 0, gap / 2, 0);
            second.Margin = stacked ? new(0) : new(gap / 2, 0, 0, 0);
        }
        ArrangePair(false);
        pair.SizeChanged += (_, e) => ArrangePair(e.NewSize.Width < threshold);
        return pair;
    }
    static Border Pad(Control child, double x, double y) => new() { Child = child, Padding = new Thickness(x, y) };
    static Border Box(Control child, double pad = 16) => new()
    {
        Background = PanelColor,
        BorderBrush = LineColor,
        BorderThickness = new(1),
        Padding = new Thickness(pad),
        CornerRadius = new(12),
        Child = child
    };
    static Border RuleLine() => new() { Background = LineColor, Height = 1 };
    static ScrollViewer Scroll(Control child) => new() { Content = child, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    static Control Brand(bool small = false)
    {
        if (small) return Artwork.Brand();
        var wordmark = Stack(0);
        var prefix = Text("CROSS PLATFORM", 10.5, Mint, true);
        prefix.LetterSpacing = 1.1;
        var title = Text("Cloud Sync", 20, Ink, true);
        title.LetterSpacing = -.45;
        title.FontWeight = FontWeight.Bold;
        wordmark.Children.Add(prefix);
        wordmark.Children.Add(title);
        var brand = Across(10, Artwork.Brand(), wordmark);
        AutomationProperties.SetName(brand, T("App"));
        return brand;
    }
    enum Tone { Regular, Primary, Ghost, Quiet, Google, Selected, Warning, Danger, Link }
    static Button Btn(string title, Tone tone = Tone.Regular, string? icon = null, bool onlyIcon = false, bool left = false)
    {
        var (fg, bg, hover) = tone switch
        {
            Tone.Google => (Rail, "#F7F9FD", "#DFE8F8"),
            Tone.Primary => (Rail, "#62E1CE", "#87F0DF"),
            Tone.Selected => (Mint, "#163334", "#1D4141"),
            Tone.Warning => (Alert, "#3B2E25", "#503B28"),
            Tone.Danger => (Danger, "#3D252F", "#51303D"),
            Tone.Regular => (Ink, "#222C3E", "#303D55"),
            Tone.Link => (Mint, "#00000000", "#132831"),
            Tone.Quiet => (Muted, "#00000000", "#202A3D"),
            _ => (Ink, "#00000000", "#232D40")
        };
        var button = new Button
        {
            Tag = title,
            CornerRadius = new(8),
            Background = Brush.Parse(bg),
            Foreground = fg,
            BorderThickness = new(1),
            BorderBrush = tone == Tone.Regular ? Brush.Parse("#344158") : Brushes.Transparent,
            Height = tone == Tone.Google ? 52 : 44,
            MinWidth = onlyIcon ? 44 : 0,
            Padding = onlyIcon ? new(7, 0) : new(left ? 11 : tone is Tone.Quiet or Tone.Link or Tone.Ghost ? 9 : 15, 0),
            HorizontalAlignment = left || tone == Tone.Google ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            HorizontalContentAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        var contents = Across(9);
        if (tone == Tone.Google) contents.Children.Add(Artwork.Google());
        else if (icon != null) contents.Children.Add(Artwork.Glyph(icon, fg, onlyIcon || left ? 19 : 17));
        if (!onlyIcon) contents.Children.Add(Text(T(title), tone == Tone.Google ? 16 : 14, fg, tone != Tone.Link));
        button.Content = contents;
        button.GotFocus += (_, _) => button.BringIntoView();
        AutomationProperties.SetName(button, T(title));
        if (onlyIcon) ToolTip.SetTip(button, T(title));
        button.Template = new FuncControlTemplate<Button>((control, _) =>
        {
            var element = new ContentPresenter
            {
                Content = control.Content,
                CornerRadius = control.CornerRadius,
                BorderThickness = control.BorderThickness,
                Padding = control.Padding,
                HorizontalContentAlignment = control.HorizontalContentAlignment,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            void Paint()
            {
                element.Background = control.IsPointerOver || control.IsPressed ? Brush.Parse(hover) : control.Background;
                element.BorderBrush = control.IsKeyboardFocusWithin ? Sky : control.BorderBrush;
                element.Opacity = !control.IsEnabled ? .55 : control.IsPressed ? .78 : 1;
            }
            control.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsPointerOverProperty || e.Property == Button.IsPressedProperty ||
                    e.Property == IsKeyboardFocusWithinProperty || e.Property == IsEnabledProperty) Paint();
            };
            Paint();
            return element;
        });
        return button;
    }
    Button Action(string title, Func<Task> action, Tone tone = Tone.Regular, string? icon = null, bool onlyIcon = false, bool left = false)
    {
        var button = Btn(title, tone, icon, onlyIcon, left);
        button.Click += async (_, _) => await Execute(action);
        return button;
    }
    static Control AlertLine(string text, bool warning = true)
    {
        var color = warning ? Alert : Sky;
        var icon = Artwork.Glyph(warning ? "Alert" : "Info", color);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 10, 0);
        return new Border
        {
            Background = Brush.Parse(warning ? "#33291F" : "#192741"),
            CornerRadius = new(8),
            Padding = new(14, 12),
            Child = Columns("Auto,*", icon, Text(text, 13.5, color))
        };
    }
    // Keep the indicator and label on the same center line at any text scale.
    static CheckBox Tick(string key, bool value)
    {
        var toggle = new CheckBox
        {
            Content = T(key),
            MinHeight = 44,
            IsChecked = value,
            Padding = new(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        AutomationProperties.SetName(toggle, T(key));
        toggle.Template = new FuncControlTemplate<CheckBox>((control, _) =>
        {
            var mark = Artwork.Glyph("Check", Rail, 16);
            var indicator = new Border
            {
                Name = "TickIndicator",
                Child = mark,
                Width = 20,
                Height = 20,
                CornerRadius = new(5),
                BorderThickness = new(1),
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = Text(T(key));
            label.Margin = new(11, 0, 0, 0);
            var row = Columns("Auto,*", indicator, label);
            row.Background = Brushes.Transparent;
            var frame = new Border
            {
                Child = row,
                BorderThickness = new(1),
                Padding = new(4, 3),
                CornerRadius = new(7),
                Margin = new(-5, 0, 0, 0)
            };
            void Paint()
            {
                bool selected = control.IsChecked == true;
                mark.IsVisible = selected;
                indicator.Background = selected ? Mint : control.IsPointerOver ? PanelColor : Rail;
                indicator.BorderBrush = selected || control.IsPointerOver ? Mint : Subtle;
                frame.BorderBrush = control.IsKeyboardFocusWithin ? Sky : Brushes.Transparent;
                frame.Opacity = control.IsEnabled ? 1 : .55;
            }
            control.PropertyChanged += (_, e) =>
            {
                if (e.Property == CheckBox.IsCheckedProperty || e.Property == IsPointerOverProperty ||
                    e.Property == IsKeyboardFocusWithinProperty || e.Property == IsEnabledProperty) Paint();
            };
            Paint();
            return frame;
        });
        return toggle;
    }
    static TextBox Field(string? value, string? placeholder = null) => new()
    {
        Text = value,
        PlaceholderText = placeholder == null ? null : T(placeholder),
        MinHeight = 44,
        VerticalContentAlignment = VerticalAlignment.Center,
        SelectionBrush = Brush.Parse("#266365"),
        Background = Rail,
        Foreground = Ink,
        BorderBrush = LineColor,
        CornerRadius = new(7),
        Padding = new(12, 8)
    };
    static Control FieldGroup(string title, Control field, string? hint = null)
    {
        var panel = Stack(6);
        panel.Children.Add(Text(T(title), 14, Ink, true));
        AutomationProperties.SetName(field, T(title));
        panel.Children.Add(field);
        if (hint != null) panel.Children.Add(Hint(hint));
        return panel;
    }
}
