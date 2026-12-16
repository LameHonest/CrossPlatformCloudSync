using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

public sealed partial class MainWindow
{
    internal static Window StartupNotice(LaunchStatus status)
    {
        string heading = status == LaunchStatus.Busy ? "ProfileBusy" : "ProfileUnavailable";
        var close = Btn("Close", Tone.Primary);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        var message = Stack(16);
        message.Children.Add(Text(T(heading), 23, Ink, true));
        message.Children.Add(Text(T(heading + "Hint"), 15, Muted));
        message.Children.Add(close);
        var window = new Window
        {
            Title = T("App"),
            Icon = Artwork.Icon(),
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Surface,
            Content = Pad(message, 24, 24)
        };
        close.Click += (_, _) => window.Close();
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        window.Opened += (_, _) => close.Focus();
        return window;
    }

    Button Choice(string key, string? label = null, Tone tone = Tone.Regular, string? icon = null, bool left = false, bool iconOnly = false)
    {
        var button = Btn(label ?? key, tone, icon, iconOnly, left);
        button.Click += (_, _) =>
        {
            if (TopLevel.GetTopLevel(button) is Window window && window != this) window.Close(key);
        };
        return button;
    }

    Control Sheet(string title, Control[] controls, params string[] options)
    {
        var content = Stack(16);
        foreach (var item in controls) content.Children.Add(item);
        var menu = title is "More" or "AppMenu";
        if (menu)
        {
            var commands = Stack(2);
            foreach (var key in options.Where(k => k != "Cancel"))
            {
                if (key is "Exit" or "Unbind") commands.Children.Add(RuleLine());
                commands.Children.Add(Choice(key, null, key is "Unbind" or "Exit" ? Tone.Danger : Tone.Ghost, key, true));
            }
            content.Children.Add(commands);
        }
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var ordered = menu ? new[] { "Cancel" } : options.Where(k => k == "Cancel").Concat(options.Where(k => k != "Cancel").Reverse()).ToArray();
        foreach (var key in ordered)
        {
            var style = key switch
            {
                "Cancel" or "Cleanup" => Tone.Quiet,
                "Later" => Tone.Regular,
                "Unbind" or "Revoke" or "Trash" => Tone.Danger,
                _ => key == options.FirstOrDefault() ? Tone.Primary : Tone.Regular
            };
            var button = Choice(key, null, style);
            button.Margin = new Thickness(6, 4, 0, 4);
            actions.Children.Add(button);
        }
        var top = Pad(Text(T(title), 24, Ink, true), 24, 19);
        var bottom = new Border
        {
            Background = Rail,
            BorderBrush = LineColor,
            BorderThickness = new(0, 1, 0, 0),
            Padding = new(18, 10, 24, 10),
            Child = actions
        };
        return Rows("Auto,*,Auto", top, Scroll(new Border { Padding = new(24, 0, 24, 21), Child = content }), bottom);
    }
    Size DialogSize(string title)
    {
        var (width, height) = title switch
        {
            "Resolve" or "History" or "Add" or "Attach" or "Cleanup" => (704, 690),
            "Settings" or "Preview" => (594, 650),
            "More" => (594, 600),
            "AppMenu" => (426, 310),
            "Local" or "Remote" => (586, 490),
            "PrivacyTitle" or "Exclusions" or "Protect" or "Restore" => (562, 495),
            _ => (520, 345)
        };
        return new Size(Math.Clamp(Bounds.Width - 40, 390, width), Math.Clamp(Bounds.Height - 35, 310, height));
    }

    async Task<string> Ask(string title, Control[] controls, params string[] options)
    {
        var size = DialogSize(title);
        var dialog = new Window
        {
            Title = T("App"),
            Icon = Icon,
            Background = Surface,
            Width = size.Width,
            Height = size.Height,
            MinWidth = 390,
            MinHeight = 270,
            CanMinimize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = Sheet(title, controls, options)
        };
        EnableNavigation(dialog);
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(""); };
        return await dialog.ShowDialog<string>(this) ?? "";
    }
    async Task<bool> Confirm(string title, string message, string action = "Confirm") =>
        await Ask(title, [Text(T(message), 15)], action, "Cancel") == action;
    Task Pause(Binding b, bool paused) => vm.Run(async () => { vm.Save(b with { Paused = paused }); await vm.Check(b.FolderId); });

    static Control FolderDetails(Row row)
    {
        var block = Stack(6);
        block.Children.Add(Text(row.Name, 17, Ink, true));
        block.Children.Add(Text(row.Binding!.Root, 13, Muted));
        block.Children.Add(Text(row.FolderId.ToString(), 12, Subtle));
        return Box(block);
    }
    async Task Menu(Row row)
    {
        var b = row.Binding!;
        var answer = await Ask("More", [FolderDetails(row)], "Open", b.Paused ? "Resume" : "Pause", "Exclusions", "Protect", "Change", "Unbind", "Cancel");
        switch (answer)
        {
            case "Open": await Open(b.Root); break;
            case "Pause": case "Resume": await Pause(b, !b.Paused); break;
            case "Change": await Bind(row); break;
            case "Protect": await Protect(b); break;
            case "Exclusions":
                var review = await vm.Run(() => vm.Compare(row.FolderId));
                await MasksDialog(review.Review, null); break;
            case "Unbind":
                if (await Confirm("Unbind", "UnbindNote", "Unbind")) await vm.Run(() => { vm.Service.Unbind(row.FolderId); return Task.CompletedTask; });
                break;
        }
    }

    Control[] SettingsFields(TextBox name, TextBox seconds, CheckBox startup, CheckBox hide)
    {
        var device = FieldGroup("Device", name, "DeviceHelp");
        seconds.Width = 90;
        var interval = FieldGroup("Interval", Across(10, seconds, Hint("Seconds")), "IntervalHint");
        var sync = ResponsivePair(device, interval, "1.35*,*", 495, 20);
        var behavior = Stack(3);
        behavior.Children.Add(Text(T("StartupSection"), 15, Ink, true));
        behavior.Children.Add(startup);
        behavior.Children.Add(hide);
        behavior.Children.Add(Hint("AutoHint"));
        var account = Stack(7);
        account.Children.Add(Across(9, Artwork.Glyph("Drive", Mint, 20), Text(T("Account"), 15, Ink, true)));
        account.Children.Add(Text(T("AccountId") + "   " + state.User, 13, Muted));
        account.Children.Add(Hint("AccountHelp"));
        var actions = new WrapPanel();
        actions.Children.Add(Choice("Logout", null, Tone.Regular, "Exit"));
        actions.Children.Add(Choice("Revoke", null, Tone.Quiet));
        account.Children.Add(actions);
        return [sync, RuleLine(), behavior, RuleLine(), account];
    }
    async Task Settings()
    {
        var name = Field(state.Device.Name);
        var seconds = Field(state.Options.Seconds.ToString());
        var startup = Tick("Startup", state.Options.Startup);
        var hide = Tick("Hide", state.Options.Hide);
        string answer = await Ask("Settings", SettingsFields(name, seconds, startup, hide), "Save", "Cancel");
        if (answer == "Save")
        {
            if (!int.TryParse(seconds.Text, out int n) || !Options.IsValidInterval(n))
            {
                await Ask("Settings", [AlertLine(T("IntervalHint"))], "Close");
                return;
            }
            var settings = new Options(n, startup.IsChecked == true, hide.IsChecked == true);
            string label = name.Text?.Trim() ?? "";
            await vm.Run(() => { vm.Configure(settings, label); return Task.CompletedTask; });
        }
        if (answer == "Logout" || answer == "Revoke" && await Confirm("Revoke", "RevokeNote", "Revoke"))
        {
            vm.CancelBackground();
            await vm.Run(() => vm.Logout(answer == "Revoke"));
        }
    }

    async Task Interrupted(Row row)
    {
        if (!await Confirm("Recovery", "RecoveryNote", "ChooseBackup")) return;
        var path = await vm.Run(() => Task.FromResult(vm.Service.PreserveInterrupted(row.FolderId)));
        await Ask("LocalSaved", [Text(path)], "Close");
    }
}
