using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using System.Diagnostics;
using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

public sealed partial class MainWindow : Window
{
    readonly MainViewModel vm;
    Screen state = null!;
    readonly Border body = new();
    readonly Border busy = new() { IsVisible = false };
    readonly ProgressBar progress = new()
    {
        Height = 3,
        VerticalAlignment = VerticalAlignment.Top,
        IsVisible = false,
        Foreground = Mint,
        IsIndeterminate = true,
        IsHitTestVisible = false
    };
    internal bool CaptureLayouts { get; init; }
    internal bool IsWorking => working;
    internal Func<Task<string?>>? SelectFolder { get; init; }
    internal Action<string>? OpenDirectory { get; init; }
    internal Action<string>? OpenBrowser { get; init; }
    bool working;
    CancellationTokenSource? loginCancel;
    string page = "Library", filter = "FilterAll", search = "";
    ScrollViewer? listScroll;
    TextBox? searchBox;
    int layoutClass = -1;
    bool searching;
    bool ShortScreen => Bounds.Height < 580;
    bool RailOnly => Bounds.Width < 965 || ShortScreen;
    bool Tight => Bounds.Width < 798;

    public MainWindow(MainViewModel model)
    {
        DataContext = vm = model;
        vm.Updated += () => Dispatcher.UIThread.Post(async () =>
        {
            if (working || !IsVisible || quitting) return;
            var fresh = await vm.Read();
            if (!working && !quitting)
            {
                state = fresh;
                Render();
            }
        });
        Title = T("App");
        Width = 1080; Height = 700; MinWidth = 545; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Surface;
        Integrate();
        EnableNavigation(this);
        KeyDown += async (_, e) =>
        {
            if (e.Handled || working || state?.User == null) return;
            if (e.Key == Key.F5) { e.Handled = true; await Execute(() => vm.Run(() => vm.Check())); }
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
            {
                e.Handled = true;
                page = "Library";
                searching = true;
                Render();
                searchBox?.Focus();
                searchBox?.SelectAll();
            }
            if (e.Key == Key.Escape && (searching || search.Length > 0))
            {
                search = ""; searching = false; e.Handled = true; Render();
            }
        };
        Content = new Grid { Children = { body, busy, progress } };
        body.Child = Text(T("Loading"), 15, Muted);
        body.Child.HorizontalAlignment = HorizontalAlignment.Center;
        SizeChanged += (_, _) =>
        {
            if (state != null && !working && LayoutClass() != layoutClass) Render();
        };
        Opened += async (_, _) =>
        {
            if (!Program.Smoke && Screens.ScreenFromWindow(this) is { } screen)
            {
                Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling - 32);
                Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling - 62);
                if (OperatingSystem.IsLinux() && screen.Bounds.Width <= 1366 && screen.Bounds.Height <= 900)
                    WindowState = WindowState.Maximized;
            }
            await Execute(() => vm.Run(vm.Startup));
            if (CaptureLayouts) await Screenshots();
        };
    }

    static void EnableNavigation(Window window)
    {
        XYFocus.SetNavigationModes(window, XYFocusNavigationModes.Enabled);
        KeyboardNavigation.SetTabNavigation(window, KeyboardNavigationMode.Cycle);
        window.KeyDown += (_, e) =>
        {
            if (!e.Handled && e.Key is Key.Down or Key.Up or Key.Left or Key.Right &&
                window.FocusManager?.GetFocusedElement() == null)
            {
                window.FocusManager?.FindFirstFocusableElement()?.Focus(NavigationMethod.Directional);
                e.Handled = true;
            }
        };
    }

    int LayoutClass() => (Bounds.Width < 750 ? 1 : 0) + (RailOnly ? 2 : 0) + (Tight ? 4 : 0) +
        (Bounds.Height < 580 ? 8 : 0) + (Bounds.Width < 690 ? 16 : 0);

    async Task Execute(Func<Task> action)
    {
        if (working || quitting) return;
        working = true;
        progress.IsVisible = true;
        body.IsEnabled = false;
        string? error = null;
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            await Task.Run(() => vm.Record(e));
            error = e.Message switch
            {
                "oauth" => T("NoConfig"),
                "space" => T("Space"),
                "limit" => T("Limit"),
                "name" or "folder" or "path" or "collision" => T("Invalid"),
                _ => HelpFor(MainViewModel.Code(e).ToString())
            };
        }
        finally
        {
            if (!quitting) state = await vm.Read();
            working = false;
            progress.IsVisible = false;
            body.IsEnabled = true;
            if (!quitting) Render();
        }
        if (error != null && !quitting) await Ask("AppError", [AlertLine(error)], "Close");
    }

    void Render()
    {
        layoutClass = LayoutClass();
        var offset = listScroll?.Offset ?? default;
        var focused = searchBox?.IsFocused == true;
        var focusKey = (FocusManager?.GetFocusedElement() as Button)?.Tag as string;
        var caret = searchBox?.CaretIndex ?? 0;
        listScroll = null;
        searchBox = null;
        if (state.User == null)
        {
            searching = false;
            page = "Library"; filter = "FilterAll"; search = "";
            body.Child = Welcome();
        }
        else
        {
            body.Child = Workspace();
            if (listScroll != null) listScroll.Offset = offset;
            if (focused && searchBox != null)
            {
                searchBox.Focus();
                searchBox.CaretIndex = Math.Min(search.Length, caret);
            }
        }
        if (focusKey != null)
            Dispatcher.UIThread.Post(() =>
            {
                if (!working && !quitting && IsActive)
                    body.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Tag, focusKey))?.Focus(NavigationMethod.Directional);
            }, DispatcherPriority.Loaded);
    }

    Control Welcome()
    {
        bool single = Bounds.Width < 750;
        bool compact = Bounds.Height < 580 || (Bounds.Width < 965 && !single);
        var mark = Brand();
        var center = Stack(compact ? 13 : 18);
        var heading = Text(T("Welcome"), compact ? 34 : 42, Ink, true);
        center.Children.Add(heading);
        center.Children.Add(Text(T("Intro"), compact ? 15 : 16, Muted));
        var connect = Action("Connect", Login, Tone.Google);
        connect.HorizontalAlignment = HorizontalAlignment.Stretch;
        connect.Margin = new Thickness(0, compact ? 5 : 13, 0, 0);
        var buttons = Stack(7);
        buttons.Children.Add(connect);
        var access = Action("Privacy", Privacy, Tone.Quiet, "Privacy");
        access.HorizontalAlignment = HorizontalAlignment.Center;
        buttons.Children.Add(access);
        center.Children.Add(buttons);
        if (state.Error != null) center.Children.Add(AlertLine(HelpFor(state.Error)));
        if (!state.Configured)
        {
            center.Children.Add(AlertLine(T("NoConfig")));
            center.Children.Add(Action("Guide", SetupHelp, Tone.Link, "Info"));
        }
        var footer = Columns("*,Auto", Action("Backups", Backups, Tone.Quiet, "Backups"),
            Action("MoreTools", AppOptions, Tone.Quiet, "More", true));
        var lower = Stack(9);
        lower.Children.Add(RuleLine());
        lower.Children.Add(footer);
        var area = Rows("Auto,*,Auto", mark, Scroll(Pad(center, 0, compact ? 5 : 20)), lower);
        area.Children[1].VerticalAlignment = VerticalAlignment.Center;
        area.MaxWidth = 354;
        area.HorizontalAlignment = HorizontalAlignment.Stretch;
        var left = new Border { Background = Rail, Child = area, Padding = new Thickness(compact ? 28 : 46, compact ? 22 : 41, compact ? 28 : 46, compact ? 15 : 23) };
        var art = new Border { Child = Artwork.Lakeside(), ClipToBounds = true, Background = PanelColor };
        if (single)
        {
            if (Bounds.Height < 580) return left;
            return Rows("116,*", art, left);
        }
        // Keep the introductory copy readable at 125–150% desktop scaling.
        var split = Columns("46*,54*", left, art);
        split.ColumnDefinitions[0].MinWidth = 382;
        split.ColumnDefinitions[0].MaxWidth = 610;
        return split;
    }

    static Control[] PrivacyFields() => [
        FieldGroup("Access",Text(T("Disclosure"),14,Muted)),
        FieldGroup("DriveFiles",Text(T("DisclosureStorage"),14,Muted)),
        AlertLine(T("DisclosureSafety"),false)
    ];
    Task Privacy() => Ask("PrivacyTitle", PrivacyFields(), "Close");

    Task SetupHelp() => Ask("Guide", [Text(T("GuideText")), Text(T("GuideTest"), 14, Muted)], "Close");

    async Task AppOptions()
    {
        var answer = await Ask("AppMenu", [], "Privacy", "OpenLog", "Exit", "Cancel");
        switch (answer)
        {
            case "Privacy": await Privacy(); break;
            case "OpenLog": await Open(vm.Data); break;
            case "Exit": await Quit(); break;
        }
    }
    Task Open(string path) => Task.Run(() =>
    {
        FileTree.SafeRoot(path);
        if (OpenDirectory != null) { OpenDirectory(path); return; }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    });
    Task Backups() => Task.Run(() => Open(Directory.CreateDirectory(Path.Join(vm.Data, "backups")).FullName));
    async Task Quit()
    {
        if (quitting) return;
        quitting = true;
        loginCancel?.Cancel();
        vm.CancelBackground();
        await vm.Run(() => { vm.Stop(); return Task.CompletedTask; });
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime) lifetime.Shutdown();
    }
    async Task Login()
    {
        if (!state.Configured) { await SetupHelp(); return; }
        loginCancel = new();
        var cancel = Btn("Cancel");
        cancel.HorizontalAlignment = HorizontalAlignment.Center;
        cancel.Click += (_, _) => loginCancel?.Cancel();
        var wait = Stack(18);
        var logo = Brand();
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        wait.Children.Add(logo);
        wait.Children.Add(CenteredText(T("Browser"), 18, Ink, true));
        wait.Children.Add(cancel);
        busy.Child = Box(wait, 28);
        busy.Child.HorizontalAlignment = HorizontalAlignment.Center;
        busy.Child.VerticalAlignment = VerticalAlignment.Center;
        busy.Background = Brush.Parse("#B20A0E18");
        busy.IsVisible = true;
        OAuth auth;
        try { auth = await vm.Run(() => vm.Login(loginCancel.Token, OpenBrowser)); }
        finally { busy.IsVisible = false; busy.Child = null; loginCancel.Dispose(); loginCancel = null; }
        if (!auth.Persistent && !await Confirm("Connect", "Session", "UseSession")) return;
        await vm.Run(async () => { vm.Enter(auth); await vm.Check(); });
    }
    async Task<string?> Pick()
    {
        if (SelectFolder != null) return await SelectFolder();
        var items = await StorageProvider.OpenFolderPickerAsync(new() { Title = T("Choose"), AllowMultiple = false });
        return items.FirstOrDefault()?.TryGetLocalPath();
    }
}
