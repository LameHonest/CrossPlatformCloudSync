using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CrossPlatformCloudSync.Core;
using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

public sealed partial class MainWindow
{
    double HeaderInset => ShortScreen ? 14 : 30;
    static bool NeedsHelp(Row row) => row.State is not (Status.Synced or Status.Unbound or Status.Paused or Status.Waiting
        or Status.Upload or Status.Download or Status.Busy or Status.Queued or Status.Checking);

    Button Nav(string key)
    {
        var button = Btn(key, page == key ? Tone.Selected : Tone.Quiet, key, RailOnly, !RailOnly);
        button.Height = 44;
        if (RailOnly) button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Click += (_, _) =>
        {
            page = key;
            listScroll = null;
            Render();
        };
        return button;
    }
    Control Sidebar()
    {
        var top = Stack(5);
        var brand = Pad(Brand(RailOnly), RailOnly ? 0 : 9, 0);
        brand.Height = 44;
        brand.Margin = new(0, 0, 0, ShortScreen ? 11 : 17);
        if (RailOnly) brand.HorizontalAlignment = HorizontalAlignment.Center;
        top.Children.Add(brand);
        foreach (var key in new[] { "Library", "Activity", "Backups" }) top.Children.Add(Nav(key));
        var bottom = Stack(6);
        var settings = Action("Settings", Settings, Tone.Quiet, "Settings", RailOnly, !RailOnly);
        var tools = Action("MoreTools", AppOptions, Tone.Quiet, "More", RailOnly, !RailOnly);
        if (RailOnly) settings.HorizontalAlignment = tools.HorizontalAlignment = HorizontalAlignment.Center;
        bottom.Children.Add(settings);
        bottom.Children.Add(tools);
        var divider = RuleLine();
        divider.Margin = new(0, 10, 0, 8);
        bottom.Children.Add(divider);
        var status = state.Error != null ? T(state.Error) : T(state.Temporary ? "SessionOnly" : "Connected");
        var tint = state.Error != null || state.Temporary ? Alert : Good;
        var icon = Artwork.Glyph("Drive", tint, 21);
        if (RailOnly)
        {
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(icon, T("Drive") + " · " + status);
            bottom.Children.Add(icon);
        }
        else
        {
            var drive = Stack(0);
            drive.Children.Add(Text(T("Drive"), 14, Ink, true));
            drive.Children.Add(Text(status, 12.5, tint));
            bottom.Children.Add(Pad(Columns("30,*", icon, drive), 10, 0));
        }
        return new Border
        {
            Background = Rail,
            BorderBrush = LineColor,
            BorderThickness = new(0, 0, 1, 0),
            Padding = new(RailOnly ? 10 : 16, HeaderInset, RailOnly ? 10 : 16, ShortScreen ? 12 : 21),
            Child = Rows("Auto,*,Auto", top, new Border(), bottom)
        };
    }

    Control Workspace()
    {
        var area = Stack(ShortScreen ? 9 : 17);
        var header = Text(T(page switch { "Activity" => "ActivityTitle", "Backups" => "BackupTitle", _ => "Folders" }),
            Tight ? 23 : 28, Ink, true);
        var actions = Across(10);
        if (page == "Backups") actions.Children.Add(Action("BrowseBackups", Backups, Tone.Regular, "Open", Tight));
        else
        {
            actions.Children.Add(Action("All", () => vm.Run(() => vm.Check()), Tone.Regular, "All", Tight));
            if (page == "Library" && (state.Folders.Length > 0 || state.Error != null))
                actions.Children.Add(Action("Add", () => Bind(null), Tone.Primary, "Add"));
        }
        area.Children.Add(Columns("*,Auto", header, actions));
        if (state.Error != null && page != "Backups")
        {
            var message = T("Failed") + " " + HelpFor(state.Error);
            if (DateTimeOffset.TryParse(state.Cache, out var time)) message += "  " + T("Cache") + " " + Date(time);
            area.Children.Add(AlertLine(message));
        }
        Control content;
        if (page == "Library" && state.Folders.Length == 0 && state.Error == null)
            content = FirstFolder();
        else if (page == "Library")
        {
            listScroll = Scroll(new StackPanel());
            area.Children.Add(Filters());
            RefreshList();
            content = listScroll;
        }
        else if (page == "Activity")
        {
            area.Children.Add(Text(T("ActivityIntro"), 14, Muted));
            content = Versions();
        }
        else
        {
            area.Children.Add(Text(T("BackupIntro"), 14, Muted));
            content = BackupList();
        }
        var foot = Columns("25,*", Artwork.Glyph("Device", Subtle, 17), Short(state.Device.Name, 14, Muted));
        foot.MaxWidth = 200;
        foot.ClipToBounds = true;
        var info = Tight ? null : Short(T("Ready"), 13, Subtle);
        var bottom = Columns("192,*", foot, info ?? new TextBlock());
        bottom.IsVisible = !ShortScreen || !Tight;
        if (info != null) info.HorizontalAlignment = HorizontalAlignment.Right;
        bottom.Margin = new(0, 13, 0, 0);
        area.Margin = new(0, 0, 0, ShortScreen ? 6 : 18);
        var main = Rows("Auto,*,Auto", area, content, bottom);
        var panel = new Border { Child = main, Padding = new(Tight ? 17 : 32, HeaderInset, Tight ? 17 : 32, ShortScreen ? 10 : 18) };
        return Columns(RailOnly ? "68,*" : "212,*", Sidebar(), panel);
    }

    Control FirstFolder()
    {
        var copy = Stack(15);
        copy.MaxWidth = 340;
        copy.Children.Add(CenteredText(T("EmptyList"), Tight ? 24 : 29, Ink, true));
        copy.Children.Add(CenteredText(T("StartHint"), 15, Muted));
        var add = Action("Add", () => Bind(null), Tone.Primary, "Add");
        add.HorizontalAlignment = HorizontalAlignment.Center;
        add.Margin = new(0, 7, 0, 0);
        copy.Children.Add(add);
        var text = Pad(copy, Tight ? 15 : 28, ShortScreen ? 10 : 26);
        text.VerticalAlignment = VerticalAlignment.Center;
        var art = new Border { Child = Artwork.Lakeside(), ClipToBounds = true };
        var layout = Columns("51*,49*", Scroll(text), art);
        layout.ColumnDefinitions[0].MinWidth = 270;
        return new Border
        {
            Background = PanelColor,
            Child = layout,
            CornerRadius = new(16),
            ClipToBounds = true,
            BorderBrush = LineColor,
            BorderThickness = new(1)
        };
    }

    Control Filters()
    {
        var filters = Across(4);
        foreach (string key in new[] { "FilterAll", "Attention", "Cloud" })
        {
            var count = state.Folders.Count(g => MatchesFilter(key, g));
            string label = T(key) + (key == "FilterAll" || count == 0 || Bounds.Width < 650 ? "" : "  " + count);
            var btn = Btn(label, key == filter ? Tone.Selected : Tone.Quiet);
            btn.Height = 44;
            btn.Padding = new(Tight ? 8 : 12, 0);
            btn.Tag = "filter/" + key;
            btn.Click += (_, _) => { filter = key; listScroll = null; Render(); };
            filters.Children.Add(btn);
        }
        searchBox = Field(search, "Search");
        searchBox.MinHeight = searchBox.Height = 44;
        searchBox.Width = Tight ? double.NaN : 194;
        searchBox.InnerLeftContent = Pad(Artwork.Glyph("Search", Subtle, 16), 8, 0);
        searchBox.TextChanged += (sender, _) =>
        {
            if (sender != searchBox) return;
            search = searchBox.Text ?? "";
            RefreshList();
        };
        if (Tight)
        {
            bool show = searching || search.Length > 0;
            var toggle = Btn(show ? "Close" : "Search", Tone.Quiet, show ? "Close" : "Search", true);
            toggle.Click += (_, _) =>
            {
                searching = !show;
                search = "";
                Render();
                if (searching) searchBox?.Focus();
            };
            return Columns("*,Auto", show ? searchBox : filters, toggle);
        }
        return Columns("*,Auto", filters, searchBox);
    }
    static bool MatchesFilter(string name, Row row) => name switch
    {
        "Attention" => NeedsHelp(row),
        "Cloud" => row.Binding == null,
        _ => true
    };
    void RefreshList()
    {
        if (listScroll == null) return;
        var list = Stack(0);
        var rows = state.Folders.Where(r => MatchesFilter(filter, r) &&
            r.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        var commandWidth = rows.Any(r => r.State == Status.Recovery) ? 286 : 266;
        foreach (var r in rows)
        {
            list.Children.Add(FolderRow(r, commandWidth));
            list.Children.Add(RuleLine());
        }
        if (rows.Length == 0)
        {
            var clear = Btn("Clear", Tone.Link);
            clear.Click += (_, _) => { search = ""; filter = "FilterAll"; Render(); };
            var empty = Across(10, Hint("NoResults"), clear);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            list.Children.Add(Pad(empty, 6, 20));
        }
        listScroll.Content = list;
    }

    Control FolderRow(Row row, int commandWidth)
    {
        var b = row.Binding;
        var display = state.Folders.Count(x => x.Name == row.Name) > 1 ? row.Name + " · " + row.FolderId.ToString("N")[..8] : row.Name;
        var meta = Stack(3);
        meta.Children.Add(Short(display, 16, Ink, true));
        var source = row.Latest;
        var desc = source == null ? T("NotUploaded") : Size(source.Files.Sum(f => f.Size)) + "  ·  " + DeviceLabel(source);
        meta.Children.Add(Short(desc, 13, Muted));
        var identity = Columns("72,*", Artwork.Badge(row.FolderId), meta);
        identity.VerticalAlignment = VerticalAlignment.Center;
        var tint = row.State == Status.Synced ? Good : NeedsHelp(row) ? Alert :
            row.State == Status.Paused ? Muted : Sky;
        var symbol = NeedsHelp(row) ? "Alert" : row.State switch
        {
            Status.Synced or Status.Paused or Status.Unbound or Status.Waiting => row.State.ToString(),
            _ => "Sync"
        };
        var status = Stack(4);
        var statusIcon = Artwork.Glyph(symbol, tint, 16);
        statusIcon.HorizontalAlignment = HorizontalAlignment.Left;
        status.Children.Add(Columns("22,*", statusIcon, Text(T(row.State.ToString()), 14, tint, true)));
        var check = Short(Date(b?.Checked), 13, Muted);
        ToolTip.SetTip(check, T("Last") + " · " + Date(b?.Checked));
        status.Children.Add(check);
        status.VerticalAlignment = VerticalAlignment.Center;

        var operations = Across(5);
        if (b == null) operations.Children.Add(Action("Choose", () => Bind(row), Tone.Regular, "Open"));
        else
        {
            var action = row.State switch
            {
                Status.Conflict or Status.ConfirmReplace or Status.ConfirmRemoval or Status.ConfirmMasks or Status.Empty
                    => Action("Resolve", () => Resolve(row), Tone.Warning),
                Status.Recovery => Action("ChooseBackup", () => Interrupted(row), Tone.Warning),
                Status.Paused => Action("Resume", () => Pause(b, false), Tone.Regular),
                Status.Missing => Action("Change", () => Bind(row), Tone.Regular),
                Status.Auth => Action("Settings", Settings),
                _ => Action("Sync", () => vm.Run(() => vm.Check(row.FolderId)), Tone.Regular, "Sync", Tight)
            };
            operations.Children.Add(action);
            operations.Children.Add(Action("History", () => History(row), Tone.Quiet, "History", true));
            operations.Children.Add(Action("More", () => Menu(row), Tone.Quiet, "More", true));
        }
        foreach (var c in operations.Children.OfType<Button>()) c.Tag = row.FolderId + "/" + c.Tag;
        var group = Stack(11);
        if (Tight)
        {
            group.Children.Add(identity);
            group.Children.Add(Columns("*,Auto", status, operations));
        }
        else
        {
            // Reserve the same action column even for rows with only one command.
            operations.HorizontalAlignment = HorizontalAlignment.Right;
            group.Children.Add(Columns($"*,184,{commandWidth}", identity, status, operations));
        }
        if (NeedsHelp(row) && row.State != Status.Conflict)
            group.Children.Add(Text(HelpFor(row.State.ToString()), 13, Alert));
        return Pad(group, 4, ShortScreen ? 12 : 17);
    }

    static Control EmptyNotice(string key, string glyph)
    {
        var message = Stack(12);
        var icon = Artwork.Glyph(glyph, Mint, 32);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        message.Children.Add(icon);
        message.Children.Add(CenteredText(T(key), 16, Muted, true));
        message.VerticalAlignment = VerticalAlignment.Center;
        var holder = Pad(message, 18, 14);
        holder.VerticalAlignment = VerticalAlignment.Center;
        return Scroll(holder);
    }

    Control Versions()
    {
        var list = Stack(0);
        var folders = state.Folders.ToDictionary(r => r.FolderId);
        var count = 0;
        void More()
        {
            foreach (var s in state.Activity.Skip(count).Take(50))
            {
                var labels = Stack(3);
                labels.Children.Add(Short(s.FolderName, 15, Ink, true));
                labels.Children.Add(Short(DeviceLabel(s) + "  ·  " + Size(s.Files.Sum(f => f.Size)), 13, Muted));
                var date = Text(Date(s.CreatedUtc), 13, Muted);
                if (Tight) labels.Children.Add(date);
                var side = Across(12);
                if (!Tight) side.Children.Add(date);
                if (folders.TryGetValue(s.FolderId, out var row) && row.Binding != null)
                    side.Children.Add(Action("History", () => History(row), Tone.Quiet, "History", true));
                else if (!Tight) side.Children.Add(new Border { Width = 44 });
                list.Children.Add(Pad(Columns("60,*,Auto", Artwork.Badge(s.FolderId), labels, side), 4, 13));
                list.Children.Add(RuleLine());
                count++;
            }
            if (count < state.Activity.Length)
            {
                var more = Btn("ShowMore", Tone.Link);
                more.Click += (_, _) => { list.Children.Remove(more); More(); };
                list.Children.Add(more);
            }
        }
        More();
        if (count == 0) return EmptyNotice("NoActivity", "Activity");
        return listScroll = Scroll(list);
    }

    Control BackupList()
    {
        var list = Stack(0);
        foreach (var group in state.Backups)
        {
            var labels = Stack(4);
            var name = state.Folders.FirstOrDefault(r => r.FolderId == group.FolderId)?.Name ?? group.FolderId.ToString();
            labels.Children.Add(Short(name, 15, Ink, true));
            labels.Children.Add(Text($"{group.Count} {T(group.Count == 1 ? "BackupCountOne" : "BackupCount")}  ·  {Date(group.Last)}", 13, Muted));
            var open = Action("OpenBackup", () => Open(group.Path), Tone.Regular, "Open", Tight);
            list.Children.Add(Pad(Columns("60,*,Auto", Artwork.Badge(group.FolderId), labels, open), 4, 14));
            list.Children.Add(RuleLine());
        }
        if (state.Backups.Length == 0) return EmptyNotice("NoBackups", "Backups");
        return listScroll = Scroll(list);
    }
}
