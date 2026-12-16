using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public sealed record Catalog(Known[] Items, Dictionary<string, ObjectInfo> Objects)
{
    public Graph Graph(Guid folderId)
    {
        var versions = Items.Where(k => k.Version.FolderId == folderId).ToArray();
        if (versions.Any(k => !Objects.ContainsKey(k.Info.Id))) throw new SyncFailure(Status.Incomplete);
        var graph = new Graph(folderId, versions.Select(k => k.Version));
        if (graph.Heads.Any(h => !Available(h))) throw new SyncFailure(Status.Incomplete);
        return graph;
    }
    public bool Available(Snapshot s) => Objects.TryGetValue(s.ArchiveFileId, out var f) && !f.Manifest &&
        f.FolderId == s.FolderId && f.Snapshot == s.SnapshotId && f.Size is > 0 and <= Format.MaxZip &&
        (f.Digest == null || f.Digest == s.ArchiveSha256);
    public ObjectInfo[] Cleanup(Guid folderId)
    {
        var graph = Graph(folderId);
        var keep = graph.Keep(Available);
        return graph.Nodes.Values.Where(s => !keep.Contains(s.SnapshotId) && Available(s)).Select(s => Objects[s.ArchiveFileId]).ToArray();
    }
}
public class SyncFailure(Status status) : Exception(status.ToString())
{
    public Status Status => status;
}
