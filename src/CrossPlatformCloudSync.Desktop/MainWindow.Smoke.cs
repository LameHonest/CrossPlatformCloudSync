using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using Avalonia.VisualTree;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

public sealed partial class MainWindow
{
    internal static Func<Task>? VerifyInteractions { get; set; }

    static Point CenterOf(Control element, Control parent)
    {
        var offset = element.TranslatePoint(new Point(element.Bounds.Width / 2, element.Bounds.Height / 2), parent);
        return offset ?? throw new InvalidOperationException("Detached element");
    }

    static void CheckAlignment(Control view, string screen)
    {
        void Aligned(double first, double second, string label)
        {
            if (Math.Abs(first - second) > 1.1)
                throw new InvalidOperationException($"{screen} misaligned {label}: {first} vs {second}");
        }

        var controls = view.GetVisualDescendants().OfType<Control>().ToList();
        foreach (var toggle in controls.OfType<CheckBox>())
        {
            var parts = toggle.GetVisualDescendants().OfType<Control>().ToList();
            var indicator = parts.Single(c => c.Name == "TickIndicator");
            var text = parts.OfType<TextBlock>().Single();
            Aligned(CenterOf(indicator, toggle).Y, CenterOf(text, toggle).Y, "checkbox");
        }

        var buttons = controls.OfType<Button>().Where(b => b.Content is StackPanel && b.Tag is string).ToArray();
        double? navStart = null;
        foreach (var button in buttons)
        {
            var content = (StackPanel)button.Content!;
            if (content.Bounds.Height == 0) continue;
            var center = CenterOf(content, button);
            Aligned(center.Y, button.Bounds.Height / 2, "button " + button.Tag);
            if (button.HorizontalContentAlignment == HorizontalAlignment.Center)
                Aligned(center.X, button.Bounds.Width / 2, "button " + button.Tag);
            else if (content.Children.LastOrDefault() is TextBlock label)
            {
                var start = label.TranslatePoint(default, view)!.Value.X;
                navStart ??= start;
                Aligned(start, navStart.Value, "menu " + button.Tag);
            }
        }

        if (screen.StartsWith("empty", StringComparison.Ordinal))
        {
            var title = controls.OfType<TextBlock>().Single(t => t.Text == T("EmptyList"));
            var action = buttons.Single(b => Equals(b.Tag, "Add"));
            Aligned(CenterOf(title, view).X, CenterOf(action, view).X, "first folder");
        }
    }

    // Only --smoke uses these synthetic rows and the disposable profile.
    async Task Screenshots()
    {
        async Task Capture(string name)
        {
            await Task.Delay(180);
            CheckAlignment(body, name);
            var pixels = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
            using var bitmap = new RenderTargetBitmap(pixels);
            bitmap.Render(this);
            bitmap.Save(Path.Join(vm.Data, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        if (Program.ExportIcon)
        {
            using var output = new BinaryWriter(File.Create(Path.Join(vm.Data, "CrossPlatformCloudSync.ico")));
            int[] sizes = [16, 24, 32, 48, 64, 128, 256];
            var icons = sizes.Select(Artwork.RenderIcon).ToArray();
            output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                output.Write((byte)(sizes[i] % 256)); output.Write((byte)(sizes[i] % 256));
                output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)32);
                output.Write(icons[i].Length); output.Write(offset); offset += icons[i].Length;
            }
            foreach (var icon in icons) output.Write(icon);
            File.WriteAllBytes(Path.Join(vm.Data, "CrossPlatformCloudSync.png"), icons.Last());
        }
        if (T("App") != ProductInfo.Name || CrossPlatformCloudSync.Desktop.Resources.Labels.Any(s => s.Contains("game", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Unexpected branding in desktop strings.");
        foreach (var status in Enum.GetNames<Status>())
            if (!CrossPlatformCloudSync.Desktop.Resources.Contains(status)) throw new InvalidOperationException("Missing status: " + status);
        var initial = state with { Configured = true };
        state = initial;
        Render();
        await Capture("window");
        // Fixed sample values keep documentation independent of the user's profile and clock.
        var now = new DateTimeOffset(2026, 5, 14, 15, 25, 0, TimeSpan.Zero);
        var device = new Device(new Guid(100, 0, 0, new byte[8]), "Studio PC");
        var count = 0;
        Row Example(string name, Status status, string source, int mb)
        {
            var id = new Guid(++count, 0, 0, new byte[8]);
            var local = new Binding("Example", id, name, "/home/alex/Documents/" + name, Paused: status == Status.Paused, Checked: now.AddMinutes(-count * 8));
            var version = new Snapshot(1, id, name, new Guid(1000 + count, 0, 0, new byte[8]), [], device.Id, source, now.AddHours(-count),
                [], "demo", "", "", [new Entry("Reports/annual.pdf", mb * 1048576, "")]);
            return new(id, name, status == Status.Unbound ? null : local, version, status);
        }
        var demo = initial with
        {
            User = "Example",
            Device = device,
            Folders = [
            Example("Client notes",Status.Synced,"Studio PC",18),
            Example("Design files",Status.Conflict,"Work laptop",7),
            Example("Documents",Status.Synced,"Work laptop",35),
            Example("Invoices",Status.Unbound,"Studio PC",8),
            Example("Photo archive",Status.Paused,"Work laptop",25),
            Example("Research",Status.Synced,"Studio PC",12)
        ]
        };
        demo = demo with { Activity = demo.Folders.Select(r => r.Latest!).ToArray() };
        state = demo with { Folders = [] };
        Render();
        await Capture("empty");
        page = "Activity";
        state = demo with { Activity = [] };
        Render();
        await Capture("no-activity");
        page = "Backups";
        state = demo;
        Render();
        await Capture("no-backups");
        state = demo with { Backups = [new(demo.Folders[1].FolderId, "/home/alex/Backups", 3, now.UtcDateTime)] };
        Render();
        await Capture("backups");
        page = "Library";
        state = demo;
        Render();
        await Capture("list");
        filter = "Attention";
        Render();
        if (listScroll?.Content is not StackPanel filtered || filtered.Children.Count != 2)
            throw new InvalidOperationException("Attention filter failed");
        filter = "FilterAll";
        search = "docu";
        Render();
        if (listScroll?.Content is not StackPanel found || found.Children.Count != 2)
            throw new InvalidOperationException("Library search failed");
        search = "";
        page = "Activity";
        Render();
        await Capture("activity");
        state = demo with { Activity = Enumerable.Range(0, 51).Select(i => demo.Activity[0] with { SnapshotId = Guid.NewGuid(), FolderName = "File " + i }).ToArray() };
        Render();
        await Task.Delay(110);
        var more = body.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "ShowMore"));
        more.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(110);
        if (!body.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "File 50"))
            throw new InvalidOperationException("Activity pagination failed");
        page = "Library";
        state = demo with
        {
            Folders = [
            Example("Recovering", Status.Recovery, "Office", 2),
            Example("Storage disconnected", Status.Missing, "Studio", 6),
            Example("Sign-in required", Status.Auth, "Home", 1),
            Example("Preparing", Status.Queued, "Office", 4)
        ]
        };
        Render();
        await Capture("needs-attention");
        page = "Library";
        foreach (var (width, height) in new[] { (1280, 800), (1024, 640), (853, 533), (800, 480), (640, 410) })
        {
            Width = width; Height = height;
            await Task.Delay(110);
            state = demo;
            Render();
            await Capture($"library-{width}");
            if (width is 640 or 853 or 1280)
            {
                state = demo with { Folders = [] };
                Render();
                await Capture($"empty-{width}");
            }
            state = initial;
            Render();
            await Capture($"login-{width}");
        }
        state = demo;
        Width = 1080; Height = 700;
        await Task.Delay(160);
        string suffix = "-desktop";
        async Task CaptureSheet(string title, Control[] fields, params string[] actions)
        {
            var size = DialogSize(title);
            var sheet = Sheet(title, fields, actions);
            var view = new Border
            {
                Width = size.Width,
                Height = size.Height,
                Child = sheet,
                Background = Surface,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            body.Child = view;
            await Task.Delay(180);
            CheckAlignment(view, title);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)view.Width, (int)view.Height));
            bitmap.Render(view);
            bitmap.Save(Path.Join(vm.Data, title + suffix + ".png"), PngBitmapEncoderOptions.Default);
            if (title == "Settings" && suffix == "-desktop")
            {
                var signOut = view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "Logout"));
                var footer = ((Grid)sheet).Children.Last();
                if (signOut.TranslatePoint(new Point(0, signOut.Bounds.Height), view)!.Value.Y > footer.TranslatePoint(default, view)!.Value.Y)
                    throw new InvalidOperationException("Account actions below the fold");
            }
            var buttons = ((Grid)sheet).Children.Last().GetVisualDescendants().OfType<Button>().ToArray();
            if (buttons.Length == 0) throw new InvalidOperationException("Missing footer: " + title);
            foreach (var button in buttons)
            {
                var pos = button.TranslatePoint(default, view);
                if (pos == null || pos.Value.Y < 0 || pos.Value.Y + button.Bounds.Height > view.Height ||
                    pos.Value.X < 0 || pos.Value.X + button.Bounds.Width > view.Width)
                    throw new InvalidOperationException("Dialog action outside viewport: " + title);
            }
        }
        var root = "/home/alex/Documents/Studio/Design/Projects/Brand identity/Print and digital/Final versions/Design files";
        var file = new Entry("Drafts/cover.pdf", 7340032, new string('a', 64));
        var binding = demo.Folders[1].Binding! with { Root = root };
        var snap = demo.Activity[1] with { Files = [file], ArchiveSha256 = new string('b', 64), TreeSha256 = Format.Tree([file]) };
        var second = snap with { SnapshotId = new Guid(2002, 0, 0, new byte[8]), DeviceName = "Home office", CreatedUtc = now.AddDays(-3) };
        var review = new Review(binding, [file with { Sha256 = new string('d', 64) }], new Graph(binding.FolderId, [snap, second]), Status.Conflict);
        async Task MainSheets()
        {
            await CaptureSheet("Resolve", CompareFields(review, now, "Local application data"), "Later", "Cancel");
            await CaptureSheet("Settings", SettingsFields(Field(device.Name), Field("60"), Tick("Startup", false), Tick("Hide", true)), "Save", "Cancel");
            await CaptureSheet("History", HistoryFields(demo.Folders[1], [snap, second], s => s == snap), "Full", "Cleanup", "Close");
            await CaptureSheet("Add", BindingFields(false, root, Field("Design files"), Patterns([]), Field("", "ProcessHint"), Tick("Auto", false),
                [file], ["settings.ini"]), "Add", "Preview", "Cancel");
            await CaptureSheet("AppMenu", [], "Privacy", "OpenLog", "Exit", "Cancel");
            await CaptureSheet("More", [FolderDetails(demo.Folders[1] with { Binding = binding })], "Open", "Pause", "Exclusions", "Protect", "Change", "Unbind", "Cancel");
            await CaptureSheet("Protect", ProtectionFields(Field("Editor.exe"), Tick("Auto", true)), "Save", "Cancel");
            await CaptureSheet("Cleanup", [Text(T("CleanupInfo")), Tick(snap.SnapshotId + "  7 MiB", false),
                Tick(second.SnapshotId + "  7 MiB", true)], "Preview", "Cancel");
        }
        await MainSheets();
        Width = 853; Height = 533;
        await Task.Delay(160);
        suffix = "";
        await MainSheets();
        await CaptureSheet("PrivacyTitle", PrivacyFields(), "Close");
        await CaptureSheet("Guide", [Text(T("GuideText")), Text(T("GuideTest"), 14, Muted)], "Close");
        await CaptureSheet("Name", [Text(T("Duplicate")), Text("Design files"), Hint(root)], "Attach", "Separate", "Cancel");
        await CaptureSheet("Recovery", [Text(T("RecoveryNote"), 15)], "ChooseBackup", "Cancel");
        await CaptureSheet("Revoke", [Text(T("RevokeNote"), 15)], "Revoke", "Cancel");
        await CaptureSheet("Exclusions", [FieldGroup("Masks", Patterns(["*.ini"]), "MasksExample"), Hint("MasksHint")], "Preview", "Cancel");
        await CaptureSheet("Preview", [Summary([file], ["settings.ini"]), Text(T("MasksHint"))], "ApplyMasks", "Cancel");
        await CaptureSheet("Restore", [Text(Description(snap)), Differences(review.Local, snap.Files), Hint("MasksHint"), AlertLine(T("ReplaceNote"))], "Restore", "Cancel");
        await CaptureSheet("Local", [Text(device.Name), Text(T("PublishNote")), Hint(snap.DeviceName), Differences(snap.Files, review.Local)], "Local", "Cancel");
        await CaptureSheet("Remote", [Text(Description(snap)), Text(T("ReplaceNote")), Differences(review.Local, snap.Files)], "Remote", "Cancel");
        await CaptureSheet("Unbind", [Text(T("UnbindNote"), 15)], "Unbind", "Cancel");
        Width = 545; Height = 410;
        await Task.Delay(160);
        suffix = "-small";
        await MainSheets();
        if (VerifyInteractions != null) await VerifyInteractions();
        await Quit();
    }
}
