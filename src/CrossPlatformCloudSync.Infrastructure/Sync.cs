using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public record Review(Binding Binding, Entry[] Local, Graph Graph, Status Status)
{
    public string Hash => Format.Tree(Local);
    public Entry[] RestoreFiles(Snapshot snapshot)
    {
        var current = new Masks(Binding.Patterns);
        var previous = new Masks(snapshot.ExcludePatterns);
        return [.. snapshot.Files.Where(f => !current.Match(f.Path)), .. Local.Where(f => previous.Match(f.Path))];
    }
}
public sealed partial class SyncEngine
{
    void EnsureFree(Guid folderId)
    {
        if (db.Get<Journal>(StateTable.ApplyJournal, account, folderId) != null) throw new SyncFailure(Status.Recovery);
        if (db.Get<Pending>(StateTable.PendingOperation, account, folderId) != null) throw new SyncFailure(Status.Checking);
    }
    public void Unbind(Guid folderId)
    {
        if (db.Get<Journal>(StateTable.ApplyJournal, account, folderId) != null) throw new SyncFailure(Status.Recovery);
        db.Batch([(StateTable.Binding, account, folderId, null, ""), (StateTable.Queue, account, folderId, null, ""), (StateTable.PendingOperation, account, folderId, null, "")]);
    }
    public Review Inspect(Guid folderId, Catalog catalog)
    {
        var b = db.Binding(account, folderId);
        var graph = catalog.Graph(folderId);
        var local = FileTree.Scan(b.Root, b.Patterns);
        var common = graph.Nodes.GetValueOrDefault(b.Base ?? default);
        var status = Decision.Compare(b, local, graph.Heads, common);
        return new(b, local, graph, status);
    }
    async Task<Review> Check(Review r, CancellationToken ct)
    {
        var fresh = Inspect(r.Binding.FolderId, await CatalogAsync(ct));
        if (!fresh.Graph.Tips.SequenceEqual(r.Graph.Tips) || fresh.Hash != r.Hash ||
            fresh.Binding.Base != r.Binding.Base || fresh.Binding.Root != r.Binding.Root ||
            !fresh.Binding.Patterns.SequenceEqual(r.Binding.Patterns)) throw new SyncFailure(Status.Busy);
        Guard(fresh.Binding);
        await Stable(fresh.Binding, fresh.Local, ct);
        return fresh;
    }
    public async Task<Status> Sync(Guid folderId, CancellationToken ct = default, Catalog? catalog = null)
    {
        var b = db.Binding(account, folderId);
        if (db.Get<Journal>(StateTable.ApplyJournal, account, folderId) != null) return Status.Recovery;
        if (b.Paused) return Status.Paused;
        if (!Directory.Exists(b.Root)) return Status.Missing;
        Guard(b);
        catalog ??= await CatalogAsync(ct);
        var pending = db.Get<Pending>(StateTable.PendingOperation, account, folderId);
        if (pending != null)
        {
            await Stable(b, FileTree.Scan(b.Root, b.Patterns), ct);
            return await Resume(b, pending, catalog, ct);
        }
        var r = Inspect(folderId, catalog);
        switch (r.Status)
        {
            case Status.Synced:
                db.Save(Applied(b, r.Graph.Heads.Single()));
                return Status.Synced;
            case Status.Upload:
                await Stable(b, r.Local, ct);
                return await Publish(r, b, r.Local, b.Root, null, ct);
            case Status.Download:
                return await Take(r, r.Graph.Heads.Single(), false, ct);
            default: return r.Status;
        }
    }
    async Task<Status> Publish(Review r, Binding b, Entry[] files, string source, string? backup, CancellationToken ct)
    {
        Guard(b);
        if (files.Length == 0) return Status.Empty;
        var pending = await Prepare(b, files, r.Graph.Tips, source, ct, r.Hash, backup);
        return await Resume(r.Binding, pending, await CatalogAsync(ct), ct);
    }
    async Task<Status> Take(Review r, Snapshot chosen, bool merge, CancellationToken ct)
    {
        var b = r.Binding;
        if (!chosen.ExcludePatterns.SequenceEqual(b.Patterns)) return Status.ConfirmMasks;
        var dir = await Fetch(chosen, ct);
        r = await Check(r, ct);
        if (merge)
        {
            var backup = db.Backup(b.FolderId);
            FileTree.Copy(b.Root, backup, r.Local);
            return await Publish(r, b, chosen.Files, dir, backup, ct);
        }
        await Apply(b, r.Local, chosen, dir, ct);
        return Status.Synced;
    }
    public async Task<Status> Choose(Review r, Guid? selected, bool restore = false, CancellationToken ct = default)
    {
        var b = r.Binding;
        EnsureFree(b.FolderId);
        r = await Check(r, ct);
        if (selected == null)
        {
            if (r.Local.Length == 0) return Status.Empty;
            return await Publish(r, b, r.Local, b.Root, null, ct);
        }
        var pick = r.Graph.Nodes[selected.Value];
        if (!restore && !r.Graph.Tips.Contains(pick.SnapshotId)) throw new SyncFailure(Status.Incomplete);
        if (restore && !pick.ExcludePatterns.SequenceEqual(b.Patterns))
        {
            // Restore only files governed by both rule sets. Ignore newly excluded files even in old archives.
            var saved = await Fetch(pick, ct);
            var files = r.RestoreFiles(pick);
            Format.Tree(files);
            r = await Check(r, ct);
            var backup = db.Backup(b.FolderId);
            FileTree.Copy(b.Root, backup, r.Local);
            var projected = db.NewDir("inbox");
            var oldMasks = new Masks(pick.ExcludePatterns);
            foreach (var f in files)
            {
                var input = oldMasks.Match(f.Path) ? backup : saved;
                File.Copy(FileTree.FileAt(input, f.Path), FileTree.FileAt(projected, f.Path, true));
            }
            return await Publish(r, b, files, projected, backup, ct);
        }
        return await Take(r, pick, restore || r.Status == Status.Conflict, ct);
    }
    public async Task<Status> ChangeMasks(Review r, string[] patterns, Entry[] preview, bool fromCloud, CancellationToken ct = default)
    {
        EnsureFree(r.Binding.FolderId);
        r = await Check(r, ct);
        var b = r.Binding with { Rules = new Masks(patterns).Patterns };
        Verify(b, preview);
        if (fromCloud)
        {
            if (!r.Graph.Heads.Any(h => h.ExcludePatterns.SequenceEqual(b.Patterns))) throw new InvalidDataException();
            // Re-enter first binding. Never infer deletion from a rule change.
            db.Save(b with { Base = null, Tree = null });
            return Status.Queued;
        }
        if (r.Graph.Heads.Length > 1 || r.Status is not (Status.Waiting or Status.Upload or Status.Synced))
            throw new SyncFailure(Status.Conflict);
        if (preview.Length == 0 && r.Graph.Heads.Length == 0) { db.Save(b); return Status.Waiting; }
        return await Publish(r, b, preview, b.Root, null, ct);
    }
    public async Task Export(Review r, Guid? id, string emptyFolder, CancellationToken ct = default)
    {
        FileTree.ValidateFolder(emptyFolder, db.Data, db.Bindings().Select(x => x.Root));
        if (Directory.EnumerateFileSystemEntries(emptyFolder).Any()) throw new IOException("occupied");
        if (id == null) FileTree.Copy(r.Binding.Root, emptyFolder, r.Local);
        else
        {
            var item = r.Graph.Nodes[id.Value];
            FileTree.Copy(await Fetch(item, ct), emptyFolder, item.Files);
        }
    }
}
