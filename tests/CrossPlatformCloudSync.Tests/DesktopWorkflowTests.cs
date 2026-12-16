using System.Web;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Desktop;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class DesktopLayoutTests
{
    static T[] Controls<T>(Window window) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Where(c => c.IsVisible).ToArray();

    static async Task Until(Func<bool> condition, string reason)
    {
        var start = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - start > 20000) Assert.Fail("Timed out awaiting " + reason);
            await Task.Delay(16);
        }
    }

    static async Task Click(Window owner, string tag, int index = 0)
    {
        await Until(() => Controls<Button>(owner).Count(b => Equals(b.Tag, tag)) > index,
            tag + " in " + string.Join(", ", Controls<Button>(owner).Select(b => b.Tag).Where(t => t != null)));
        var button = Controls<Button>(owner).Where(b => Equals(b.Tag, tag)).ElementAt(index);
        Assert.True(button.IsEffectivelyEnabled, tag);
        button.Focus();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(25);
    }

    static void KeyPress(Window window, Key key, KeyModifiers modifiers = default)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
        window.RaiseEvent(args);
        Assert.True(args.Handled);
    }

    static async Task VerifyWorkflows()
    {
        Assert.True(Program.Smoke);
        var scene = new LakesideView();
        var host = new Window { Width = 440, Height = 360, Content = scene };
        host.Show();
        await Until(() => scene.IsTimerRunning, "landscape timer on first show");
        host.Hide();
        Assert.False(scene.IsTimerRunning);
        host.Show();
        await Until(() => scene.IsTimerRunning, "landscape timer after restore");
        host.Content = null;
        await Until(() => !scene.IsTimerRunning, "landscape timer to stop after navigation");
        host.Close();

        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            var server = SingleInstance.Listen(Program.Data, () => activated.TrySetResult(), stop.Token);
            await Task.Run(() =>
            {
                Assert.Equal(LaunchStatus.Forwarded, SingleInstance.Enter(Program.Data, out var duplicate));
                Assert.Null(duplicate);
            });
            await activated.Task.WaitAsync(stop.Token);
            stop.Cancel();
            await server;
        }

        foreach (var status in new[] { LaunchStatus.Busy, LaunchStatus.Unavailable })
        {
            var notice = MainWindow.StartupNotice(status);
            notice.Show();
            await Click(notice, "Close");
            Assert.False(notice.IsVisible);
        }

        string Dir(string name) => Directory.CreateDirectory(Path.Join(Program.Data, name)).FullName;
        var db = new ProfileDatabase(Dir("desktop"));
        var origin = new ProfileDatabase(Dir("remote"));
        var id = Guid.NewGuid();
        var local = Dir("Design");
        var remote = Dir("Original");
        File.WriteAllText(Path.Join(local, "notes.md"), "local");

        using var drive = new Exchange.TestDrive();
        using var http = new HttpClient(drive, false);
        using var callback = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        var engine = new SyncEngine(origin, "test", new GoogleDriveStore(http, (_, _) => Task.FromResult("synthetic"), "test"));
        engine.Bind(id, "Design", remote);
        for (int version = 1; version <= 6; version++)
        {
            File.WriteAllText(Path.Join(remote, "notes.md"), version == 6 ? "cloud" : $"draft {version}");
            Assert.Equal(Status.Synced, await engine.Sync(id));
        }
        var vault = new OAuthTests.MemoryVault();
        var config = Exchange.SyntheticConfig(db.Data);
        var vm = new MainViewModel(db, new DriveConnection(http, vault, config), _ => Assert.Fail("Unexpected startup registration"));
        Task<string>? response = null;
        string? selected = local, opened = null;
        bool cancel = true;
        var window = new MainWindow(vm)
        {
            Width = 710,
            Height = 510,
            SelectFolder = () => Task.FromResult<string?>(selected),
            OpenDirectory = path => opened = path,
            OpenBrowser = url =>
            {
                if (cancel) return;
                var args = HttpUtility.ParseQueryString(new Uri(url).Query);
                var redirect = new Uri(args["redirect_uri"]!);
                Assert.Equal("127.0.0.1", redirect.Host);
                response = callback.GetStringAsync(redirect + "?state=" + args["state"] + "&code=test-code");
            }
        };
        Window? Modal() => window.OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
        async Task Idle()
        {
            await Until(() => !window.IsWorking || Modal() != null, "command completion");
            if (Modal() is Window modal)
                Assert.Fail("Unexpected dialog: " + string.Join(" ", Controls<TextBlock>(modal).Select(t => t.Text)));
        }
        async Task Dialog(string answer, Action<Window>? edit = null, int index = 0)
        {
            await Until(() => Modal() != null, "dialog with " + answer);
            var dialog = Modal()!;
            await Until(() => Controls<Button>(dialog).Any(b => b.Tag != null), "dialog controls");
            edit?.Invoke(dialog);
            if (answer == "Escape") dialog.RaiseEvent(new KeyEventArgs { Key = Key.Escape, RoutedEvent = InputElement.KeyDownEvent });
            else await Click(dialog, answer, index);
            await Until(() => !dialog.IsVisible, "dialog closing");
        }
        async Task Command(string tag, params string[] answers)
        {
            await Click(window, tag);
            foreach (var answer in answers) await Dialog(answer);
            await Idle();
        }
        try
        {
            window.Show();
            await Until(() => !window.IsWorking && Controls<Button>(window).Any(b => Equals(b.Tag, "Connect")), "login");
            await Command("Privacy", "Escape");
            File.Delete(config);
            await Command("Privacy", "Close");
            await Command("Guide", "Close");
            await Command("Connect", "Close");
            Exchange.SyntheticConfig(db.Data);
            await Command("Privacy", "Close");
            await Command("MoreTools", "Privacy", "Close");
            await Command("MoreTools", "OpenLog");
            Assert.Equal(db.Data, opened);
            await Command("Backups");
            Assert.Equal(Path.Join(db.Data, "backups"), opened);
            await Click(window, "Connect");
            await Command("Cancel");
            Assert.Null((await vm.Read()).User);
            cancel = false;
            await Command("Connect");
            Assert.Equal("Return to Cross Platform Cloud Sync.", await response!);
            Assert.Equal("test", (await vm.Read()).User);
            await Click(window, "Settings");
            await Dialog("Save", d => Controls<TextBox>(d)[1].Text = "14");
            await Dialog("Close");
            await Idle();
            Assert.Equal(60, vm.Settings.Seconds);
            await Click(window, "Settings");
            await Dialog("Save", d =>
            {
                Controls<TextBox>(d)[0].Text = "Office";
                Controls<TextBox>(d)[1].Text = "120";
            });
            await Idle();
            Assert.Equal(120, vm.Settings.Seconds);
            Assert.Equal("Office", db.Device.Name);
            await Command("Activity");
            await Command("Backups");
            await Command("Library");
            await Command("filter/Attention");
            await Command("Clear");
            await Command("Search");
            await Command("Close");
            await Command("filter/Cloud");
            await Command("filter/FilterAll");
            KeyPress(window, Key.F, KeyModifiers.Control);
            await Until(() => Controls<TextBox>(window).Length == 1, "search");
            Controls<TextBox>(window)[0].Text = "absent";
            await Until(() => Controls<Button>(window).Any(b => Equals(b.Tag, "Clear")), "no results");
            KeyPress(window, Key.Escape);
            KeyPress(window, Key.F5);
            await Idle();

            await Command(id + "/Choose", "Attach");
            Assert.Equal(Status.Conflict, Assert.Single((await vm.Read()).Folders).State);
            await Command(id + "/Resolve", "Local", "Cancel");
            Assert.Equal(6, drive.Manifests);
            selected = Dir("saved");
            await Command(id + "/Resolve", "Export");
            Assert.Equal("local", File.ReadAllText(Path.Join(selected, "notes.md")));
            await Command(id + "/Resolve", "Later");
            Assert.True(db.Binding("test", id).Paused);
            await Command(id + "/Resume");
            await Command(id + "/Resolve", "Remote", "Remote", "Close");
            Assert.Equal("cloud", File.ReadAllText(Path.Join(local, "notes.md")));
            var backup = Assert.Single((await vm.Read()).Backups);
            Assert.Equal("local", File.ReadAllText(Assert.Single(Directory.GetFiles(backup.Path, "notes.md", SearchOption.AllDirectories))));
            await Command(id + "/History", "Full", "Close");
            await Command(id + "/History", "Cleanup", "Preview");
            Assert.Equal(7, drive.Zips);
            await Click(window, id + "/History");
            await Dialog("Cleanup");
            await Dialog("Preview", d =>
            {
                var choices = Controls<CheckBox>(d);
                Assert.Equal(2, choices.Length);
                foreach (var choice in choices) choice.IsChecked = true;
            });
            await Dialog("Trash");
            await Idle();
            Assert.Equal(5, drive.Zips);
            Assert.Equal(7, drive.Manifests);
            await Command(id + "/History", "Cleanup", "Close");
            await Command(id + "/History", "Restore", "Cancel");
            await Command(id + "/More", "Open");
            Assert.Equal(local, opened);
            await Command(id + "/More", "Pause");
            Assert.True(db.Binding("test", id).Paused);
            await Command(id + "/More", "Resume");
            await Click(window, id + "/More");
            await Dialog("Protect");
            await Dialog("Save", d => Controls<TextBox>(d).Single().Text = "steam.exe");
            await Dialog("Close");
            await Idle();
            Assert.Empty(db.Binding("test", id).Process);
            await Click(window, id + "/More");
            await Dialog("Protect");
            await Dialog("Save", d => Controls<TextBox>(d).Single().Text = "editor.EXE");
            await Idle();
            Assert.Equal("editor", db.Binding("test", id).Process);
            await Command(id + "/More", "Exclusions", "Preview", "Cancel");
            selected = null;
            await Command(id + "/More", "Change");
            await Command(id + "/More", "Unbind", "Cancel");
            await Command(id + "/More", "Unbind", "Unbind");
            Assert.Empty(db.Bindings("test"));
            Assert.Equal("cloud", File.ReadAllText(Path.Join(local, "notes.md")));
            selected = Dir("Reports");
            await Command("Add", "Preview", "Add");
            Assert.Equal("Reports", Assert.Single(db.Bindings("test")).Name);
            var reports = db.Bindings("test").Single();
            await Click(window, reports.FolderId + "/More");
            await Dialog("Exclusions");
            await Dialog("Preview", d => Controls<TextBox>(d).Single().Text = "*.log");
            await Dialog("ApplyMasks");
            await Idle();
            Assert.Equal("*.log", Assert.Single(db.Binding("test", reports.FolderId).Patterns));
            await Command("Add", "Add", "Cancel");
            Assert.Single(db.Bindings("test"));
            selected = null;
            await Command("Add");
            drive.Offline = true;
            await Command("All");
            Assert.Equal("Offline", (await vm.Read()).Error);
            drive.Offline = false;
            await Command("All");
            Directory.Delete(reports.Root);
            await Command("All");
            await Command(reports.FolderId + "/Change");
            var interrupted = Guid.NewGuid();
            var damaged = Dir("Interrupted");
            File.WriteAllText(Path.Join(damaged, "unsaved.md"), "external edit");
            await vm.Run(async () =>
            {
                var binding = vm.Service.Bind(interrupted, "Interrupted", damaged);
                var version = (await vm.Service.CatalogAsync()).Graph(id).Heads.Single() with { FolderId = interrupted };
                var job = new Journal(Guid.NewGuid(), binding, [], version, db.Backup(interrupted), db.NewDir("inbox"),
                    Delta.Between([], version.Files), 0);
                db.Set(StateTable.ApplyJournal, "test", interrupted, job);
            });
            await Command("All");
            await Command(interrupted + "/ChooseBackup", "Cancel");
            Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
            await Command(interrupted + "/ChooseBackup", "ChooseBackup", "Close");
            Assert.Empty(db.All<Journal>(StateTable.ApplyJournal));
            Assert.True(db.Binding("test", interrupted).Paused);
            var folder = (await vm.Read()).Backups.Single(group => group.FolderId == interrupted);
            var saved = Assert.Single(Directory.GetFiles(folder.Path, "unsaved.md", SearchOption.AllDirectories));
            Assert.Equal("external edit", File.ReadAllText(saved));
            Assert.Equal("external edit", File.ReadAllText(Path.Join(damaged, "unsaved.md")));
            await Command("Settings", "Revoke", "Cancel");
            Assert.NotNull(vault.Value);
            await Command("Settings", "Revoke", "Revoke");
            Assert.Null(vault.Value);
            Assert.Equal(1, drive.Revocations);
        }
        finally
        {
            Modal()?.Close();
            vm.CancelBackground();
            await vm.Run(() => { vm.Stop(); return Task.CompletedTask; });
            window.Close();
        }
    }
}
