using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public sealed partial class SyncEngine
{
    async Task<Status> Resume(Binding binding, Pending operation, Catalog catalog, CancellationToken ct)
    {
        var version = operation.Version;
        var graph = catalog.Graph(version.FolderId);
        Guard(binding);

        var current = FileTree.Scan(binding.Root, binding.Patterns);
        bool unchanged = Format.Tree(current) == operation.LocalHash && binding.Base == operation.Base;
        if (!graph.Nodes.ContainsKey(version.SnapshotId))
        {
            var result = await PublishMissingAsync(binding, operation, graph, current, unchanged, ct);
            if (result != null) return result.Value;

            catalog = await CatalogAsync(ct);
            graph = catalog.Graph(version.FolderId);
            if (!graph.Nodes.ContainsKey(version.SnapshotId)) return Status.Checking;
        }

        VerifyPublication(operation, graph, catalog);
        if (operation.Backup == null)
        {
            Finish(binding, version);
        }
        else
        {
            if (!unchanged || graph.Heads.Length != 1 || graph.Tips[0] != version.SnapshotId)
                return DiscardPending(version.FolderId, Status.Conflict);
            await Apply(binding, current, version, Path.Join(operation.Directory, "files"), ct, operation.Backup);
        }

        if (graph.Heads.Length != 1) return Status.Conflict;
        return HasPublishedTree(binding, version) && graph.Tips[0] == version.SnapshotId
            ? Status.Synced : Status.Queued;
    }

    // Only a confirmed manifest upload permits the caller to re-list and finalize.
    async Task<Status?> PublishMissingAsync(Binding binding, Pending operation, Graph graph,
        Entry[] current, bool unchanged, CancellationToken ct)
    {
        var version = operation.Version;
        var folderId = version.FolderId;
        operation = operation with { Attempts = operation.Attempts + 1 };
        db.Set(StateTable.PendingOperation, account, folderId, operation);

        var manifest = await store.Find(operation.JsonId, ct);
        string manifestPath = Path.Join(operation.Directory, "data.json");
        if (manifest != null)
        {
            if (!manifest.Manifest || manifest.Snapshot != version.SnapshotId || manifest.FolderId != folderId ||
                !Enumerable.SequenceEqual(File.ReadAllBytes(manifestPath), await store.Manifest(operation.JsonId, ct)))
                throw new SyncFailure(Status.Incomplete);
            return Status.Checking;
        }

        if (!unchanged || !graph.Tips.SequenceEqual(version.Parents) ||
            operation.Backup == null && !HasPublishedTree(binding, version))
            return DiscardPending(folderId, Status.Queued);

        if (FileTree.HashFile(Path.Join(operation.Directory, "data.zip")) != version.ArchiveSha256 ||
            !File.ReadAllBytes(manifestPath).SequenceEqual(ManifestCodec.Encode(version)))
            throw new InvalidDataException();

        await Put(operation, false, ct);
        RecordPublicationStep(operation, "uploaded");

        var refreshed = await CatalogAsync(ct);
        if (!refreshed.Graph(folderId).Tips.SequenceEqual(version.Parents)) return Status.Queued;
        Verify(binding, current);
        if (operation.Backup == null && !HasPublishedTree(binding, version)) return Status.Queued;

        operation = operation with { Stage = "json" };
        db.Set(StateTable.PendingOperation, account, folderId, operation);
        await Put(operation, true, ct);
        RecordPublicationStep(operation, "published");
        return null;
    }

    void RecordPublicationStep(Pending operation, string step)
    {
        db.Log(operation.OperationId, step);
        Checkpoint(step);
    }

    Status DiscardPending(Guid folderId, Status result)
    {
        db.Set(StateTable.PendingOperation, account, folderId, null);
        return result;
    }

    static bool HasPublishedTree(Binding binding, Snapshot version) =>
        Format.Tree(FileTree.Scan(binding.Root, version.ExcludePatterns)) == version.TreeSha256;

    static void VerifyPublication(Pending operation, Graph graph, Catalog catalog)
    {
        var version = operation.Version;
        if (!catalog.Objects.TryGetValue(operation.JsonId, out var manifest) ||
            manifest.Snapshot != version.SnapshotId || !catalog.Available(version) ||
            !ManifestCodec.Matches(graph.Nodes[version.SnapshotId], version))
            throw new SyncFailure(Status.Incomplete);
    }
}
