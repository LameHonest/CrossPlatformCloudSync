using System.Text.Json;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    [Fact]
    public async Task BothConflictVersionsExportToFreshFoldersWithoutChangingTheBase()
    {
        await Pair();
        Write(left, "cloud"); await a.Sync(folderId);
        Write(right, "local");
        var review = b.Inspect(folderId, await b.CatalogAsync());
        Assert.Equal(Status.Conflict, review.Status);
        var local = Directory.CreateDirectory(Path.Join(root, "export-local")).FullName;
        var remote = Directory.CreateDirectory(Path.Join(root, "export-cloud")).FullName;
        await b.Export(review, null, local);
        await b.Export(review, Assert.Single(review.Graph.Tips), remote);
        Assert.Equal("local", Read(local));
        Assert.Equal("cloud", Read(remote));
        await Assert.ThrowsAsync<IOException>(() => b.Export(review, null, remote));
        await Assert.ThrowsAsync<InvalidDataException>(() => b.Export(review, null, right));
        Assert.Equal("cloud", Read(remote));
        Assert.Equal(review.Binding.Base, db.Binding(account, folderId).Base);
        Assert.Equal("local", Read(right));
        Assert.Equal(Status.Conflict, await b.Sync(folderId));
    }

    [Fact]
    public async Task InterruptedWritePreservesPartialBytesBeforeRetry()
    {
        await Pair(); Write(left, "newer"); await a.Sync(folderId);
        b.Checkpoint = stage => { if (stage == "staged") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        var journal = Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
        Write(right, "partial bytes", journal.Temp!);
        b.Checkpoint = _ => { };
        b.Recover();
        Assert.Equal("newer", Read(right));
        Assert.Empty(db.All<Journal>(StateTable.ApplyJournal));
        var saved = Directory.GetFiles(Path.Join(db.Data, "backups"), Path.GetFileName(journal.Temp!), SearchOption.AllDirectories);
        Assert.Equal("partial bytes", File.ReadAllText(Assert.Single(saved)));
    }

    [Fact]
    public async Task ExternalEditDuringRecoveryIsPreservedAndPaused()
    {
        await Pair(); Write(left, "incoming"); await a.Sync(folderId);
        b.Checkpoint = step => { if (step == "journal") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        Write(right, "unexpected change");
        var old = db.Binding(account, folderId);
        db.Save(old with { Paused = true }); b.Recover();
        db.Save(old);
        Assert.Equal(Status.Recovery, Assert.Throws<SyncFailure>(() => b.Unbind(folderId)).Status);
        Assert.Equal(Status.Recovery, Assert.Throws<SyncFailure>(() => b.Bind(folderId, "test", right)).Status);
        using var agent = new SyncAgent(db, account, b, timing: Fast);
        await agent.Cycle(folderId);
        Assert.Equal(Status.Recovery, agent.States[folderId]);
        var backup = b.PreserveInterrupted(folderId);
        Assert.Equal("unexpected change", Read(backup));
        Assert.Equal("unexpected change", Read(right));
        Assert.True(db.Binding(account, folderId).Paused);
        Assert.Null(db.Binding(account, folderId).Base);
        Assert.Empty(db.All<Journal>(StateTable.ApplyJournal));
        Assert.Throws<InvalidOperationException>(() => b.PreserveInterrupted(folderId));
    }

    [Theory]
    [InlineData("data.json")]
    [InlineData("data.zip")]
    public async Task ModifiedOutboxCannotBePublished(string component)
    {
        Write(left, "local");
        a.Checkpoint = s => { if (s == "uploaded") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        var pending = Assert.Single(da.All<Pending>(StateTable.PendingOperation));
        File.AppendAllText(Path.Join(pending.Directory, component), "changed");
        Assert.Equal(Status.Checking, Assert.Throws<SyncFailure>(() => a.Bind(folderId, "other", left)).Status);
        await Assert.ThrowsAsync<InvalidDataException>(() => a.Sync(folderId));
        Assert.Empty((await b.CatalogAsync()).Items);
        Assert.Equal("local", Read(left));
    }

    [Fact]
    public async Task LocalEditAfterUploadDiscardsObsoleteAttempt()
    {
        Write(left, "first");
        a.Checkpoint = step => { if (step == "uploaded") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        Write(left, "second");
        a.Checkpoint = _ => { };
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Empty(da.All<Pending>(StateTable.PendingOperation));
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal("second", Read(right));
    }

    [Fact]
    public async Task PublishedButUnlistedManifestIsCheckedBeforeRetry()
    {
        Write(left, "first");
        a.Checkpoint = step => { if (step == "published") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        var pending = Assert.Single(da.All<Pending>(StateTable.PendingOperation));
        var replica = new SyncEngine(da, account, new Delay(cloud, pending.Version.SnapshotId));
        Assert.Equal(Status.Checking, await replica.Sync(folderId));
        File.AppendAllText(Path.Join(cloud, pending.JsonId), "tampered");
        Assert.Equal(Status.Incomplete, (await Assert.ThrowsAsync<SyncFailure>(() => replica.Sync(folderId))).Status);
        Assert.Single(da.All<Pending>(StateTable.PendingOperation));
        Assert.Equal(2, (await store.List(default)).Length);
    }

    [Fact]
    public async Task ANewHeadDuringUploadForcesARecheckWithoutOverwritingIt()
    {
        await Pair();
        Write(right, "other"); Write(left, "local");
        a.Checkpoint = step =>
        {
            if (step == "uploaded") Task.Run(() => b.Sync(folderId)).GetAwaiter().GetResult();
        };
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Equal(Status.Conflict, await a.Sync(folderId));
        Assert.Equal("other", Read(right));
        Assert.Equal("local", Read(left));
    }

    [Fact]
    public async Task EditsDuringMergePublicationBlockLocalReplacement()
    {
        await Pair(); Write(left, "other"); await a.Sync(folderId); Write(right, "edited");
        var review = b.Inspect(folderId, await b.CatalogAsync());
        b.Checkpoint = step => { if (step == "published") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Choose(review, review.Graph.Tips.Single()));
        Write(right, "after crash");
        Assert.Equal(Status.Conflict, await new SyncEngine(db, account, store).Sync(folderId));
        Assert.Equal("after crash", Read(right));
        Assert.Empty(db.All<Pending>(StateTable.PendingOperation));
    }

    [Fact]
    public async Task MasksMustBePreviewedAndMatchAHead()
    {
        var empty = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Waiting, await a.ChangeMasks(empty, ["*.tmp"], [], false));
        Assert.Equal(Status.Empty, await a.Choose(a.Inspect(folderId, await a.CatalogAsync()), null));
        Write(left, "file");
        await a.Sync(folderId);
        var review = b.Inspect(folderId, await b.CatalogAsync());
        Assert.Equal(Status.ConfirmMasks, await b.Choose(review, review.Graph.Tips.Single()));
        await Assert.ThrowsAsync<InvalidDataException>(() => b.ChangeMasks(review, ["*.other"], [], true));
        var valid = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Empty, await a.ChangeMasks(valid, ["*"], [], false));
        Assert.Equal(["*.tmp"], da.Binding(account, folderId).Patterns);
    }

    [Fact]
    public async Task StaleAndNonHeadChoicesNeverBypassConflictReview()
    {
        await Pair();
        var before = b.Inspect(folderId, await b.CatalogAsync());
        Write(left, "later"); await a.Sync(folderId);
        Assert.Equal(Status.Busy, (await Assert.ThrowsAsync<SyncFailure>(() => b.Choose(before, null))).Status);
        var now = b.Inspect(folderId, await b.CatalogAsync());
        Assert.Equal(Status.Incomplete, (await Assert.ThrowsAsync<SyncFailure>(() => b.Choose(now, before.Graph.Tips.Single()))).Status);
        Assert.Equal(Status.Conflict, (await Assert.ThrowsAsync<SyncFailure>(() => b.ChangeMasks(now, [], now.Local, false))).Status);
        Assert.Equal("common", Read(right));
    }

    [Fact]
    public async Task CatalogChecksLegacyManifestsWithoutRemoteChecksum()
    {
        Write(left, "file"); await a.Sync(folderId);
        var item = Assert.Single((await a.CatalogAsync()).Items);
        var meta = Path.Join(cloud, item.Info.Id + ".meta");
        File.WriteAllText(meta, JsonSerializer.Serialize(item.Info with { Digest = null }));
        Assert.Single((await b.CatalogAsync()).Items);
        Assert.Single((await b.CatalogAsync()).Items);
        var path = Path.Join(cloud, item.Info.Id);
        var json = File.ReadAllText(path);
        File.WriteAllText(path, json.Replace(item.Version.DeviceName, new string('Z', item.Version.DeviceName.Length)));
        Assert.Equal("identity", (await Assert.ThrowsAsync<InvalidDataException>(() => b.CatalogAsync())).Message);
        File.AppendAllText(path, " ");
        Assert.Equal("checksum", (await Assert.ThrowsAsync<InvalidDataException>(() => b.CatalogAsync())).Message);
        await Assert.ThrowsAsync<SyncFailure>(() => a.CatalogAsync());
    }

    [Fact]
    public async Task CleanupAndExportRevalidateRemoteArchive()
    {
        await Pair();
        var review = b.Inspect(folderId, await b.CatalogAsync());
        var version = Assert.Single(review.Graph.Heads);
        var artifact = (await store.Find(version.ArchiveFileId, default))!;
        await Assert.ThrowsAsync<SyncFailure>(() => b.Clean(folderId, [artifact]));
        File.Move(Path.Join(cloud, artifact.Id), Path.Join(cloud, "detached"));
        var export = Directory.CreateDirectory(Path.Join(root, "export")).FullName;
        var error = await Assert.ThrowsAsync<SyncFailure>(() => b.Export(review, version.SnapshotId, export));
        Assert.Equal(Status.Incomplete, error.Status);
        Assert.Empty(Directory.GetFileSystemEntries(export));
        var changed = await b.CatalogAsync();
        Assert.Throws<SyncFailure>(() => changed.Graph(folderId));
    }

    [Fact]
    public async Task DirectoryAndStorageLimitsFailBeforePublishing()
    {
        Assert.Throws<InvalidDataException>(() => a.Bind(Guid.Empty, "files", left));
        Assert.Throws<InvalidDataException>(() => a.Bind(folderId, "a:b", left));
        Assert.Throws<InvalidDataException>(() => a.Bind(folderId, "files", da.Data));
        Assert.Throws<InvalidDataException>(() => a.Bind(folderId, "files", Path.GetPathRoot(root)!));
        Assert.Throws<IOException>(() => FileTree.SafeRoot(Path.Join(da.Data, "state.db")));
        Assert.Throws<InvalidDataException>(() => FileTree.Transfer(new MemoryStream([1]), Stream.Null, 2));
        Assert.Throws<InvalidDataException>(() => FileTree.Transfer(new MemoryStream([1]), Stream.Null, 0));
        Assert.Throws<InvalidDataException>(() => FileTree.Transfer(new MemoryStream([1]), Stream.Null, 1, "wrong"));
        Write(left, "a", "notes");
        Directory.CreateDirectory(Path.Join(left, "docs"));
        Assert.Throws<IOException>(() => FileTree.FileAt(left, "notes/subfile"));
        Assert.Throws<IOException>(() => FileTree.FileAt(left, "docs"));
        Assert.Throws<InvalidDataException>(() => FileTree.ValidateFolder(Path.Join(left, "docs"), da.Data, [left]));
        Assert.Throws<InvalidDataException>(() => FileTree.ValidateFolder(left, da.Data, [Path.Join(left, "docs")]));
        var skipped = new List<string>();
        Assert.Empty(FileTree.Scan(left, ["notes"], skipped));
        Assert.Equal(["notes"], skipped);
        Assert.Empty(await store.List(default));
    }

    [Fact]
    public async Task StagingCleanupPreservesUnrelatedAndLockedItems()
    {
        var unrelated = Directory.CreateDirectory(Path.Join(da.Data, "outbox", "notes")).FullName;
        var doomed = da.NewDir("outbox");
        da.PruneStaging();
        Assert.True(Directory.Exists(unrelated));
        Assert.False(Directory.Exists(doomed));
        var log = Path.Join(da.Data, "diagnostics.log");
        Directory.CreateDirectory(log);
        da.Log(folderId, "test");
        Assert.True(Directory.Exists(log));
        if (!OperatingSystem.IsWindows()) return;
        var busy = da.NewDir("outbox");
        await using var stream = File.Create(Path.Join(busy, "active"));
        da.PruneStaging();
        Assert.True(Directory.Exists(busy));
    }

    [Fact]
    public void FutureSchemaIsRejected()
    {
        var dir = Directory.CreateDirectory(Path.Join(root, "future")).FullName;
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = Path.Join(dir, "state.db"), Pooling = false }.ToString()))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=100";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidDataException>(() => new ProfileDatabase(dir));
    }
}
