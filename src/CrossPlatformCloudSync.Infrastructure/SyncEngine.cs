using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public sealed partial class SyncEngine(ProfileDatabase db, string account, IVersionStore store, TimeProvider? clock = null)
{
    readonly TimeProvider time = clock ?? TimeProvider.System;
    readonly CatalogService catalogs = new(db, account, store, clock ?? TimeProvider.System);

    public Task<Catalog> CatalogAsync(CancellationToken ct = default) => catalogs.ReadAsync(ct);
    public Task Clean(Guid folderId, ObjectInfo[] selected, CancellationToken ct = default) =>
        catalogs.CleanAsync(folderId, selected, ct);

    public Binding Bind(Guid folderId, string name, string path, bool automatic = false, string[]? masks = null)
    {
        EnsureFree(folderId);
        if (!Format.Label(name) || folderId == default) throw new InvalidDataException("name");
        FileTree.ValidateFolder(path, db.Data, db.Bindings().Where(x => x.Account != account || x.FolderId != folderId).Select(x => x.Root));
        var patterns = new Masks(masks ?? []).Patterns;
        FileTree.Space(db.Data, FileTree.Scan(path, patterns).Sum(f => f.Size) * 2);
        var b = new Binding(account, folderId, name, FileSafety.Canonical(path), Rules: patterns, Automatic: automatic);
        db.Save(b);
        return b;
    }
    Binding Applied(Binding b, Snapshot s) => b with { Base = s.SnapshotId, Tree = s.TreeSha256, Rules = s.ExcludePatterns, Checked = time.GetUtcNow() };
    async Task<Pending> Prepare(Binding b, Entry[] files, Guid[] parents, string source, CancellationToken ct, string? original = null, string? backup = null)
    {
        string work = db.NewDir("outbox"), copy = Path.Combine(work, "files");
        FileTree.Space(work, files.Sum(f => f.Size) * 2);
        FileTree.Copy(source, copy, files);
        string zip = Path.Combine(work, "data.zip");
        string sha = FileTree.Pack(copy, files, zip);
        string hash = Format.Tree(files);
        if (Format.Tree(FileTree.Scan(source, b.Patterns)) != hash) throw new IOException("changed");
        string[] ids = await store.Allocate(ct);
        var device = db.Device;
        var snapshot = new Snapshot(1, b.FolderId, b.Name, Guid.NewGuid(), parents, device.Id, device.Name, time.GetUtcNow(),
            b.Patterns, ids[0], sha, hash, files);
        snapshot.Validate();
        var json = ManifestCodec.Encode(snapshot);
        if (json.Length > Format.MaxJson) throw new InvalidDataException("limit");
        File.WriteAllBytes(Path.Join(work, "data.json"), json);
        var p = new Pending(Guid.NewGuid(), b.Base, original ?? hash, snapshot, work, ids[1], "zip", 0, backup);
        db.Set(StateTable.PendingOperation, account, b.FolderId, p);
        return p;
    }
    async Task Put(Pending p, bool manifest, CancellationToken ct)
    {
        var s = p.Version;
        string path = Path.Join(p.Directory, manifest ? "data.json" : "data.zip");
        var info = new ObjectInfo(manifest ? p.JsonId : s.ArchiveFileId, s.FolderId, s.SnapshotId, manifest, new FileInfo(path).Length, FileTree.HashFile(path));
        await store.Put(info, s.FolderName, path, ct);
    }
    async Task<string> Fetch(Snapshot s, CancellationToken ct)
    {
        string work = db.NewDir("inbox"), zip = Path.Join(work, "data.zip"), files = Path.Join(work, "files");
        var info = await store.Find(s.ArchiveFileId, ct);
        if (info == null || info.Manifest || info.FolderId != s.FolderId || info.Snapshot != s.SnapshotId || info.Size is <= 0 or > Format.MaxZip)
            throw new SyncFailure(Status.Incomplete);
        FileTree.Space(work, s.Files.Sum(f => f.Size) + info.Size);
        await store.Download(s.ArchiveFileId, zip, ct);
        FileTree.Extract(s, zip, files);
        return files;
    }
}
