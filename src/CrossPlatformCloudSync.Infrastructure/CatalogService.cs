using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

internal sealed class CatalogService(ProfileDatabase db, string account, IVersionStore store, TimeProvider time)
{
    public async Task<Catalog> ReadAsync(CancellationToken ct = default)
    {
        var all = await store.List(ct);
        var objects = all.ToDictionary(i => i.Id);
        var cached = db.All<Known>(StateTable.KnownSnapshot, account).ToDictionary(k => k.Info.Id);
        List<Known> rows = [];
        foreach (var missing in cached.Keys.Except(objects.Keys))
        {
            // A visible object omitted from the listing makes the whole listing suspect.
            if (await store.Find(missing, ct) != null) throw new SyncFailure(Status.Incomplete);
            rows.Add(cached[missing]);
        }
        foreach (var item in all.Where(o => o.Manifest))
        {
            rows.Add(await ReadManifestAsync(item, cached.GetValueOrDefault(item.Id), ct));
        }
        if (rows.Select(k => k.Version.SnapshotId).Distinct().Count() != rows.Count ||
            rows.Select(k => k.Version.ArchiveFileId).Distinct().Count() != rows.Count) throw new InvalidDataException("duplicate");
        db.Batch(rows.Where(k => !cached.ContainsKey(k.Info.Id)).Select(k => (StateTable.KnownSnapshot, account, k.Version.FolderId, (object?)k, k.Info.Id)));
        if (rows.All(k => objects.ContainsKey(k.Info.Id))) db.Set(StateTable.Preference, account, default, time.GetUtcNow().ToString("O"), "catalog");
        return new([.. rows], objects);
    }
    async Task<Known> ReadManifestAsync(ObjectInfo item, Known? existing, CancellationToken ct)
    {
        if (item.Size is <= 0 or > Format.MaxJson || !Format.Id(item.Id))
            throw new InvalidDataException("size");

        if (existing != null)
        {
            if (existing.Info != item) throw new SyncFailure(Status.Incomplete);
            if (item.Digest != null) return existing;
        }

        var bytes = await store.Manifest(item.Id, ct);
        if (bytes.Length != item.Size || item.Digest != null && Format.Digest(new MemoryStream(bytes)) != item.Digest)
            throw new InvalidDataException("checksum");

        var version = ManifestCodec.Decode(bytes);
        if (version.FolderId != item.FolderId || version.SnapshotId != item.Snapshot ||
            existing != null && !ManifestCodec.Matches(version, existing.Version))
            throw new InvalidDataException("identity");

        return new Known(item, version);
    }

    public async Task CleanAsync(Guid folderId, ObjectInfo[] selected, CancellationToken ct = default)
    {
        var catalog = await ReadAsync(ct);
        var safe = catalog.Cleanup(folderId);
        if (selected.Any(f => !safe.Contains(f))) throw new SyncFailure(Status.Incomplete);
        foreach (var item in selected)
        {
            if (await store.Find(item.Id, ct) != item) throw new SyncFailure(Status.Incomplete);
            await store.Trash(item, ct);
        }
    }
}
