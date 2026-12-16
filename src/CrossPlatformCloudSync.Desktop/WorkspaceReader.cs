using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;

namespace CrossPlatformCloudSync.Desktop;

internal sealed class WorkspaceReader(ProfileDatabase db)
{
    public Options Settings => db.Get<Options>(StateTable.Preference, "", default, "options") ?? new();

    public Screen Read(string? user, IReadOnlyDictionary<Guid, Status>? states,
        string? error, bool temporary, bool configured, Action<Exception, Guid> record)
    {
        var bindings = user == null ? [] : db.Bindings(user);
        var versions = user == null ? [] : db.All<Known>(StateTable.KnownSnapshot, user);
        var cache = user == null ? null : db.Get<string>(StateTable.Preference, user, default, "catalog");
        var activity = versions.Select(item => item.Version).OrderByDescending(v => v.CreatedUtc).ToArray();
        return new Screen(user, Rows(bindings, activity, states), error, cache, Settings, db.Device, temporary, configured)
        {
            Activity = activity,
            Backups = ReadBackups(record)
        };
    }

    // Project display rows only. The sync engine evaluates every head before any write.
    internal static Row[] Rows(Binding[] bindings, Snapshot[] activity, IReadOnlyDictionary<Guid, Status>? states)
    {
        var local = bindings.ToDictionary(b => b.FolderId);
        var heads = activity.GroupBy(v => v.FolderId).ToDictionary(group => group.Key, group =>
        {
            var parents = group.SelectMany(v => v.Parents).ToHashSet();
            return group.FirstOrDefault(v => !parents.Contains(v.SnapshotId));
        });
        return heads.Keys.Union(local.Keys).Select(id =>
        {
            var binding = local.GetValueOrDefault(id);
            var latest = heads.GetValueOrDefault(id);
            var name = binding?.Name ?? latest?.FolderName ?? id.ToString();
            var status = binding switch
            {
                null => Status.Unbound,
                { Paused: true } => Status.Paused,
                _ => states?.GetValueOrDefault(id, Status.Queued) ?? Status.Queued
            };
            return new Row(id, name, binding, latest, status);
        }).OrderBy(row => row.Name).ToArray();
    }

    BackupGroup[] ReadBackups(Action<Exception, Guid> record)
    {
        List<BackupGroup> groups = [];
        try
        {
            var parent = Path.Join(db.Data, "backups");
            if (!Directory.Exists(parent)) return [];
            FileTree.SafeRoot(parent);
            foreach (var folder in Directory.EnumerateDirectories(parent))
            {
                if (!Guid.TryParse(Path.GetFileName(folder), out var folderId)) continue;
                FileTree.SafeRoot(folder);
                var entries = new DirectoryInfo(folder).GetDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToArray();
                if (entries.Length > 0) groups.Add(new(folderId, folder, entries.Length, entries.Max(d => d.LastWriteTimeUtc)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { record(e, default); }
        return [.. groups.OrderByDescending(g => g.Last)];
    }
}
