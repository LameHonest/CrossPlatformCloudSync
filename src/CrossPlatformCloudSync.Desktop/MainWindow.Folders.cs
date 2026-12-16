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
    static string Rule(TextBox process)
    {
        var p = process.Text?.Trim() ?? "";
        if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p[..^4];
        if (p != "" && (!Format.Label(p) || p.ToLowerInvariant() is "steam" or "wineserver" or "wineserver64"))
            throw new InvalidDataException("name");
        return p;
    }
    static Control[] ProtectionFields(TextBox process, CheckBox automatic) =>
        [FieldGroup("Process", process, "ProtectionHint"), automatic, Hint("NoGuard"), AlertLine(T("Risk"))];

    async Task Protect(Binding b)
    {
        var process = Field(b.Process, "ProcessHint");
        var automatic = Tick("Auto", b.Automatic);
        if (await Ask("Protect", ProtectionFields(process, automatic),
            "Save", "Cancel") != "Save") return;
        var updated = b with { Process = Rule(process), Automatic = automatic.IsChecked == true };
        await vm.Run(() => { vm.Save(updated); return Task.CompletedTask; });
    }
    static string[] Parse(string? text) => new Masks((text ?? "").Split('\n')).Patterns;
    static Expander Details(string title, IEnumerable<string> names) => new()
    {
        Header = Text(title, 13.5, Ink, true),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Background = PanelColor,
        BorderBrush = LineColor,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        Content = new ScrollViewer { MaxHeight = 210, Content = Text(string.Join("\n", names), 13, Muted) }
    };
    static Control Summary(Entry[] files, List<string> excluded)
    {
        var view = Stack(5);
        long size = files.Sum(f => f.Size);
        view.Children.Add(Details($"{T("Included")}   {files.Length}   ·   {Size(size)}", files.Select(f => f.Path)));
        if (excluded.Count > 0) view.Children.Add(Details($"{T("Skipped")}   {excluded.Count}", excluded));
        else view.Children.Add(Hint(T("Skipped") + "   0"));
        if (size > 256 * 1024 * 1024) view.Children.Add(AlertLine(T("Large")));
        return view;
    }
    static TextBox Patterns(string[] rules, bool readOnly = false)
    {
        var input = Field(string.Join("\n", rules));
        input.AcceptsReturn = true;
        input.TextWrapping = TextWrapping.Wrap;
        input.MinHeight = 65;
        input.MaxHeight = 150;
        input.IsReadOnly = readOnly;
        input.VerticalContentAlignment = VerticalAlignment.Top;
        return input;
    }

    static Control[] BindingFields(bool existing, string root, TextBox name, TextBox masks, TextBox process, CheckBox automatic, Entry[] files, List<string> excluded)
    {
        var path = Stack(5);
        path.Children.Add(Across(8, Artwork.Glyph("Open", Mint), Caption("LocalFolder")));
        path.Children.Add(Text(root, 14));
        var protection = Stack(9);
        foreach (var item in ProtectionFields(process, automatic)) protection.Children.Add(item);
        return [Hint(existing?"LinkedHint":"NewFolderHint"), FieldGroup("Name",name),Box(path,13),Summary(files,excluded),
            FieldGroup("Masks",masks,"MasksExample"),RuleLine(),Text(T("Protect"),17,Ink,true),protection];
    }
    async Task Bind(Row? existing)
    {
        var root = await Pick();
        if (root == null) return;
        await Task.Run(() => FileTree.ValidateFolder(root, vm.Data, []));
        var name = Field(existing?.Name ?? Path.GetFileName(root));
        name.IsReadOnly = existing != null;
        var masks = Patterns(existing?.Latest?.ExcludePatterns ?? existing?.Binding?.Patterns ?? [], existing?.Latest != null);
        var process = Field(existing?.Binding?.Process, "ProcessHint");
        var automatic = Tick("Auto", existing?.Binding?.Automatic ?? false);
        string[] rules;
        string label;
        Entry[] preview;
        while (true)
        {
            rules = Parse(masks.Text);
            List<string> excluded = [];
            preview = await Task.Run(() => FileTree.Scan(root, rules, excluded));
            var action = existing == null ? "Add" : "Attach";
            var answer = await Ask(action, BindingFields(existing != null, root, name, masks, process, automatic, preview, excluded), action, "Preview", "Cancel");
            if (answer != action && answer != "Preview") return;
            label = name.Text?.Trim() ?? "";
            if (answer == action && rules.SequenceEqual(Parse(masks.Text))) break;
            foreach (Control c in new Control[] { name, masks, process, automatic }) ((Panel)c.Parent!).Children.Remove(c);
        }
        if (existing == null)
        {
            foreach (var duplicate in state.Folders.Where(r => r.Name.Equals(label, StringComparison.OrdinalIgnoreCase)))
            {
                var result = await Ask("Name", [Text(T("Duplicate")), Text(duplicate.Name + "  " + duplicate.FolderId), Hint(duplicate.Binding?.Root ?? T("Unbound"))],
                    "Attach", "Separate", "Cancel");
                if (result == "Attach") { existing = duplicate; break; }
                if (result != "Separate") return;
            }
        }
        var id = existing?.FolderId ?? Guid.NewGuid();
        var guard = Rule(process);
        var auto = automatic.IsChecked == true;
        await vm.Run(async () =>
        {
            if (existing?.Latest != null)
            {
                var g = (await vm.Service.CatalogAsync()).Graph(id);
                if (g.Heads.Length == 0) throw new SyncFailure(Status.Incomplete);
            }
            if (Format.Tree(FileTree.Scan(root, rules)) != Format.Tree(preview)) throw new SyncFailure(Status.Busy);
            var b = vm.Service.Bind(id, label, root, auto, rules);
            vm.Save(b with { Process = guard });
            await vm.Check(id);
        });
    }
}
