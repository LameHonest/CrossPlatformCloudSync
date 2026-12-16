namespace CrossPlatformCloudSync.Core;

public enum Status
{
    Waiting, Synced, Upload, Download, Conflict, Missing, Empty, ConfirmRemoval, ConfirmReplace,
    ConfirmMasks, Paused, Busy, Offline, Checking, Incomplete, Recovery, Auth, Quota, Denied, Rate, Error, Unbound, Queued, Space, Limit, Unsafe, Archive
}
// Version 1 used "game" as the local folder key. Keep existing journals readable.
public record Binding(string Account, [property: System.Text.Json.Serialization.JsonPropertyName("game")] Guid FolderId, string Name, string Root, Guid? Base = null, string? Tree = null,
    string[]? Rules = null, bool Paused = false, string Process = "", bool Automatic = false, DateTimeOffset? Checked = null)
{
    public string[] Patterns => Rules ?? [];
}
public record Delta(string[] Added, string[] Modified, string[] Removed)
{
    public static Delta Between(Entry[] from, Entry[] to)
    {
        var a = from.ToDictionary(f => f.Path);
        var b = to.ToDictionary(f => f.Path);
        return new([.. b.Keys.Except(a.Keys)], [.. a.Keys.Intersect(b.Keys).Where(k => a[k] != b[k])], [.. a.Keys.Except(b.Keys)]);
    }
}
public static class Decision
{
    public static Status Compare(Binding b, Entry[] local, Snapshot[] heads, Snapshot? common)
    {
        if (b.Paused) return Status.Paused;
        var hash = Format.Tree(local);
        if (b.Base != null && (common == null || common.SnapshotId != b.Base.Value || common.TreeSha256 != b.Tree)) return Status.Incomplete;
        if (heads.Length == 0) return b.Base != null ? Status.Incomplete : local.Length == 0 ? Status.Waiting : Status.Upload;
        if (heads.Length != 1) return Status.Conflict;
        var r = heads[0];
        if (!b.Patterns.SequenceEqual(r.ExcludePatterns)) return Status.ConfirmMasks;
        if (hash == r.TreeSha256) return Status.Synced;
        if (local.Length == 0) return common == null ? Status.Download : Status.Empty;
        if (common == null || b.Base is not Guid baseId) return Status.Conflict;
        if (r.SnapshotId == baseId) return Delta.Between(common.Files, local).Removed.Length > 0 ? Status.ConfirmRemoval : Status.Upload;
        if (hash != b.Tree) return Status.Conflict;
        if (Delta.Between(local, r.Files).Removed.Length > 0) return Status.ConfirmRemoval;
        return b.Automatic || b.Process != "" ? Status.Download : Status.ConfirmReplace;
    }
}
