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
    Control[] HistoryFields(Row row, Snapshot[] versions, Func<Snapshot, bool> available)
    {
        var result = new List<Control> { Text(row.Name, 18, Ink, true) };
        if (versions.Length == 0) result.Add(Hint("NoHistory"));
        foreach (var s in versions)
        {
            var entry = Stack(5);
            entry.Children.Add(Text(DeviceLabel(s), 15, Ink, true));
            entry.Children.Add(Hint(Date(s.CreatedUtc) + "   ·   " + Size(s.Files.Sum(f => f.Size))));
            entry.Children.Add(Hint(T("Version") + " " + s.SnapshotId.ToString("N")[..8]));
            Control action = available(s) ? Choice(s.SnapshotId.ToString(), "Restore", Tone.Regular, "Restore") : Text(T("MissingArchive"), 13, Alert);
            var line = Columns("*,Auto", entry, action);
            result.Add(Box(line, 14));
        }
        result.Add(Hint("CleanupInfo"));
        return [.. result];
    }
    async Task History(Row row)
    {
        var (r, c) = await vm.Run(() => vm.Compare(row.FolderId));
        var all = r.Graph.Nodes.Values.OrderByDescending(s => s.CreatedUtc).ToArray();
        bool full = false;
        while (true)
        {
            var visible = full ? all : all.Where(c.Available).Take(5).ToArray();
            var options = new List<string>();
            if (!full && visible.Length != all.Length) options.Add("Full");
            options.AddRange(["Cleanup", "Close"]);
            var answer = await Ask("History", HistoryFields(row, visible, c.Available), [.. options]);
            if (answer == "Full") { full = true; continue; }
            if (answer == "Cleanup") { await Cleanup(row.FolderId, c.Cleanup(row.FolderId)); return; }
            if (!Guid.TryParse(answer, out var id)) return;
            var chosen = visible.Single(s => s.SnapshotId == id);
            if (await Ask("Restore", [Text(Description(chosen)), Differences(r.Local, r.RestoreFiles(chosen)), Hint("MasksHint"), AlertLine(T("ReplaceNote"))],
                 "Restore", "Cancel") == "Restore") await Choose(r, chosen, true);
            return;
        }
    }
    async Task Cleanup(Guid folderId, ObjectInfo[] files)
    {
        if (files.Length == 0) { await Ask("Cleanup", [Text(T("NoCleanup"))], "Close"); return; }
        var checks = files.Select(f => Tick(f.Snapshot + "  " + Size(f.Size), false)).ToArray();
        if (await Ask("Cleanup", [Text(T("CleanupInfo")), .. checks], "Preview", "Cancel") != "Preview") return;
        var chosen = files.Where((f, i) => checks[i].IsChecked == true).ToArray();
        if (chosen.Length == 0) return;
        if (await Confirm("Cleanup", T("TrashNote") + "  " + Size(chosen.Sum(f => f.Size)), "Trash"))
            await vm.Run(() => vm.Service.Clean(folderId, chosen));
    }
}
