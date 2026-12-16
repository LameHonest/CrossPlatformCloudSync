using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

public sealed partial class MainWindow
{
    static string Description(Snapshot s) => DeviceLabel(s) + "   ·   " + Date(s.CreatedUtc) + "   ·   " + Size(s.Files.Sum(f => f.Size));
    static Control Differences(Entry[] from, Entry[] to)
    {
        var d = Delta.Between(from, to);
        if (d.Added.Length + d.Removed.Length + d.Modified.Length == 0) return Hint("NoChanges");
        string counts = $"{d.Added.Length} {T("Added")} · {d.Modified.Length} {T("Modified")} · {d.Removed.Length} {T("Removed")}";
        return Details(counts, d.Added.Select(p => "+  " + p).Concat(d.Modified.Select(p => "~  " + p)).Concat(d.Removed.Select(p => "−  " + p)));
    }

    Control VersionCard(string key, string action, string origin, string device, DateTimeOffset? when,
        Entry[] files, string[] rules, Entry[] compareAgainst, string location)
    {
        bool local = origin == "LocalCopy";
        var panel = Stack(10);
        var caption = Stack(3);
        caption.Children.Add(Across(8, Artwork.Glyph(origin, local ? Mint : Sky, 19), Text(T(origin), 14, local ? Mint : Sky, true)));
        caption.Children.Add(Text(device, 18, Ink, true));
        caption.Children.Add(Text(Date(when) + "   ·   " + Size(files.Sum(f => f.Size)), 13.5, Muted));
        panel.Children.Add(caption);
        var export = Choice("export/" + key, "Export", Tone.Quiet, "Export", iconOnly: true);
        if (action != "")
        {
            var pick = Choice("use/" + key, action);
            pick.HorizontalAlignment = HorizontalAlignment.Stretch;
            export.Margin = new(6, 0, 0, 0);
            panel.Children.Add(Columns("*,Auto", pick, export));
            panel.Children.Add(Hint(local ? "CloudChanges" : "LocalChanges"));
            panel.Children.Add(Differences(compareAgainst, files));
        }
        else panel.Children.Add(export);
        panel.Children.Add(Text(T("Rules") + "   " + (rules.Length == 0 ? T("None") : string.Join(", ", rules)), 13, Muted));
        panel.Children.Add(Text(location, 13, Muted));
        return Box(panel, 14);
    }

    Control[] CompareFields(Review r, DateTimeOffset? modified, string? backupRoot = null)
    {
        var choices = r.Graph.Heads;
        var list = new List<Control> { AlertLine(HelpFor(r.Status.ToString())) };
        bool canPublish = r.Local.Length > 0 && r.Status != Status.ConfirmMasks;
        var comparison = new Border();
        void ShowPair(Snapshot s)
        {
            var local = VersionCard("local", canPublish ? "Local" : "", "LocalCopy", state.Device.Name, modified, r.Local,
                r.Binding.Patterns, s.Files, r.Binding.Root);
            var action = !s.ExcludePatterns.SequenceEqual(r.Binding.Patterns) ? "AcceptMasks" : r.Status == Status.Empty ? "FromCloud" : "Remote";
            var cloud = VersionCard(s.SnapshotId.ToString(), action, "CloudCopy", DeviceLabel(s), s.CreatedUtc, s.Files, s.ExcludePatterns,
                r.Local, T("Version") + " " + s.SnapshotId.ToString("N")[..8]);
            comparison.Child = ResponsivePair(local, cloud, "*,*", 575);
        }
        if (choices.Length > 1)
        {
            var template = new FuncDataTemplate<string>((label, _) => Short(label ?? "", 13));
            var selector = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 44,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = template,
                SelectionBoxItemTemplate = template,
                ItemsSource = choices.Select(s => DeviceLabel(s) + "  ·  " + Date(s.CreatedUtc) + "  ·  " + s.SnapshotId.ToString("N")[..8]).ToArray(),
                SelectedIndex = 0
            };
            selector.SelectionChanged += (_, _) => { if (selector.SelectedIndex >= 0) ShowPair(choices[selector.SelectedIndex]); };
            list.Add(ResponsivePair(Short(r.Binding.Name, 16, Ink, true), selector, "1*,2.15*", 575));
            Avalonia.Automation.AutomationProperties.SetName(selector, T("ChooseVersion"));
        }
        else list.Add(Text(r.Binding.Name, 16, Ink, true));
        ShowPair(choices[0]);
        list.Add(comparison);
        list.Add(Hint(T("BackupInfo") + "\n" + Path.Join(backupRoot ?? vm.Data, "backups", r.Binding.FolderId.ToString())));
        return [.. list];
    }
    async Task Resolve(Row row)
    {
        var result = await vm.Run(() => vm.Compare(row.FolderId));
        var r = result.Review;
        if (r.Status is Status.Synced or Status.Upload or Status.Download or Status.Waiting)
        {
            await vm.Run(() => vm.Check(row.FolderId)); return;
        }
        if (r.Graph.Heads.Length == 0) return;
        var modified = await Task.Run(() => r.Local.Select(f => (DateTimeOffset?)File.GetLastWriteTimeUtc(FileTree.FileAt(r.Binding.Root, f.Path))).Max());
        var answer = await Ask("Resolve", CompareFields(r, modified), "Later", "Cancel");
        if (answer == "Later") { await Pause(r.Binding, true); return; }
        var parts = answer.Split('/');
        if (parts.Length != 2) return;
        Snapshot? chosen = parts[1] == "local" ? null : r.Graph.Heads.Single(s => s.SnapshotId.ToString() == parts[1]);
        if (parts[0] == "export")
        {
            var folder = await Pick();
            if (folder != null) await vm.Run(() => vm.Service.Export(r, chosen?.SnapshotId, folder));
            return;
        }
        if (chosen != null && !chosen.ExcludePatterns.SequenceEqual(r.Binding.Patterns))
        { await MasksDialog(r, chosen); return; }
        var key = chosen == null ? "Local" : "Remote";
        var details = chosen == null ? state.Device.Name : Description(chosen);
        var confirmation = new List<Control> { Text(details, 15, Ink, true), Text(T(chosen == null ? "PublishNote" : "ReplaceNote")) };
        if (chosen == null)
        {
            foreach (var s in r.Graph.Heads)
            {
                confirmation.Add(Hint(DeviceLabel(s)));
                confirmation.Add(Differences(s.Files, r.Local));
            }
        }
        else confirmation.Add(Differences(r.Local, chosen.Files));
        if (await Ask(key, [.. confirmation], key, "Cancel") != key) return;
        await Choose(r, chosen, false);
    }

    async Task Choose(Review r, Snapshot? item, bool restore)
    {
        var status = await vm.Run(async () =>
        {
            var s = await vm.Service.Choose(r, item?.SnapshotId, restore);
            await vm.Check(r.Binding.FolderId);
            return s;
        });
        if (status != Status.Synced) await Ask("Sync", [Text(HelpFor(status.ToString()))], "Close");
        else if (item != null && r.Local.Length > 0)
            await Ask("LocalSaved", [Text(Path.Join(vm.Data, "backups", r.Binding.FolderId.ToString()))], "Close");
    }
    async Task MasksDialog(Review r, Snapshot? remote)
    {
        var masks = Patterns(remote?.ExcludePatterns ?? r.Binding.Patterns, remote != null);
        if (await Ask("Exclusions", [FieldGroup("Masks", masks, "MasksExample"), Hint("MasksHint")], "Preview", "Cancel") != "Preview") return;
        string[] rules = Parse(masks.Text);
        List<string> excluded = [];
        var files = await Task.Run(() => FileTree.Scan(r.Binding.Root, rules, excluded));
        if (await Ask("Preview", [Summary(files, excluded), Text(T("MasksHint"))], remote == null ? "ApplyMasks" : "AcceptMasks", "Cancel")
           is not ("ApplyMasks" or "AcceptMasks")) return;
        await vm.Run(async () =>
        {
            var result = await vm.Service.ChangeMasks(r, rules, files, remote != null);
            if (result is not (Status.Queued or Status.Synced or Status.Waiting)) throw new SyncFailure(result);
            await vm.Check(r.Binding.FolderId);
        });
    }
}
