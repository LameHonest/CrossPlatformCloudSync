using System.Net;
using System.Net.Http.Headers;
using System.Web;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    sealed class Listing(string dir, Func<ObjectInfo[], ObjectInfo[]> adjust) : FolderStore(dir)
    {
        public override async Task<ObjectInfo[]> List(CancellationToken ct) => adjust(await base.List(ct));
    }

    [Theory]
    [InlineData("zero")]
    [InlineData("large")]
    [InlineData("id")]
    [InlineData("null")]
    public async Task InvalidManifestCannotEnterCatalog(string kind)
    {
        var bytes = "null"u8.ToArray();
        File.WriteAllBytes(Path.Join(cloud, "item"), bytes);
        var info = new ObjectInfo(kind == "id" ? "invalid/name" : "item", folderId, Guid.NewGuid(), true,
            kind switch { "zero" => 0, "large" => Format.MaxJson + 1, _ => bytes.Length });
        var bad = new SyncEngine(da, account, new Listing(cloud, _ => [info]));
        await Assert.ThrowsAsync<InvalidDataException>(() => bad.CatalogAsync());
        Assert.Empty(da.All<Known>(StateTable.KnownSnapshot));
        Assert.Null(da.Get<string>(StateTable.Preference, account, default, "catalog"));
    }

    [Fact]
    public async Task StaleListingCannotEraseTheKnownHead()
    {
        await Pair();
        var version = Assert.Single((await a.CatalogAsync()).Items);
        var incomplete = new SyncEngine(da, account, new Delay(cloud, version.Version.SnapshotId));
        Assert.Equal(Status.Incomplete, (await Assert.ThrowsAsync<SyncFailure>(() => incomplete.CatalogAsync())).Status);
        Assert.Equal(version.Info, Assert.Single(da.All<Known>(StateTable.KnownSnapshot)).Info);
        Assert.Equal("common", Read(left));
    }

    [Fact]
    public async Task CleanupAbortsIfTheArchiveDisappearsAfterListing()
    {
        for (int i = 0; i < 6; i++)
        {
            Write(left, "iteration " + i);
            Assert.Equal(Status.Synced, await a.Sync(folderId));
        }
        var catalog = await a.CatalogAsync();
        var old = Assert.Single(catalog.Cleanup(folderId));
        var unsafeListing = new Listing(cloud, rows =>
        {
            File.Move(Path.Join(cloud, old.Id), Path.Join(root, "moved"));
            return rows;
        });
        var engine = new SyncEngine(da, account, unsafeListing);
        Assert.Equal(Status.Incomplete, (await Assert.ThrowsAsync<SyncFailure>(() => engine.Clean(folderId, [old]))).Status);
        Assert.Empty(Directory.GetFiles(cloud, "*.trash"));
        Assert.Equal(6, (await store.List(default)).Count(o => o.Manifest));
    }

    [Fact]
    public async Task NewManifestMayBeTemporarilyInvisibleWithoutRepeatingPublication()
    {
        Write(left, "first");
        bool hide = true;
        var engine = new SyncEngine(da, account, new Listing(cloud, all => hide ? all.Where(o => !o.Manifest).ToArray() : all));
        Assert.Equal(Status.Checking, await engine.Sync(folderId));
        Assert.Single(da.All<Pending>(StateTable.PendingOperation));
        Assert.Null(da.Binding(account, folderId).Base);
        hide = false;
        Assert.Equal(Status.Synced, await engine.Sync(folderId));
        Assert.Empty(da.All<Pending>(StateTable.PendingOperation));
        Assert.Single(await store.List(default), o => o.Manifest);
    }

    [Fact]
    public async Task MaskChangeRechecksNewlyIncludedFilesAfterArchiveUpload()
    {
        a.Bind(folderId, "Documents", left, masks: ["*.tmp"]);
        Write(left, "kept");
        Write(left, "before", "draft.tmp");
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        var review = a.Inspect(folderId, await a.CatalogAsync());
        a.Checkpoint = step => { if (step == "uploaded") Write(left, "edited", "draft.tmp"); };
        var preview = FileTree.Scan(left, []);
        Assert.Equal(Status.Queued, await a.ChangeMasks(review, [], preview, false));
        Assert.Equal("edited", Read(left, "draft.tmp"));
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Empty(da.All<Pending>(StateTable.PendingOperation));
        Assert.Equal("*.tmp", Assert.Single(da.Binding(account, folderId).Patterns));
        Assert.Single(await store.List(default), o => o.Manifest);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedReplacementNeverCommitsAnEditMadeAfterStaging(bool editTemp)
    {
        await Pair();
        Write(left, "incoming");
        await a.Sync(folderId);
        b.Checkpoint = step =>
        {
            if (step != "staged") return;
            var journal = Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
            Write(right, "surprise", editTemp ? journal.Temp! : "01.sav");
        };
        Assert.Equal(Status.Recovery, (await Assert.ThrowsAsync<SyncFailure>(() => b.Sync(folderId))).Status);
        var held = Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
        Assert.Equal("common", Read(held.Backup));
        Assert.Equal(editTemp ? "common" : "surprise", Read(right));
        Assert.Equal(held.Before.Base, db.Binding(account, folderId).Base);
    }

    [Fact]
    public async Task RecoveryPreservesTheJournalIfBackupOrPreparedContentChanged()
    {
        await Pair();
        Write(left, "new");
        await a.Sync(folderId);
        b.Checkpoint = step => { if (step == "journal") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        var job = Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
        Write(job.Backup, "unverified");
        b.Recover();
        Assert.Equal("common", Read(right));
        Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
        Write(job.Backup, "common");
        Write(job.Prepared, "unverified");
        b.Checkpoint = _ => { };
        b.Recover();
        Assert.Empty(db.All<Journal>(StateTable.ApplyJournal));
        Assert.Equal("common", Read(right));
        Assert.Equal(job.Before.Base, db.Binding(account, folderId).Base);
    }

    [Fact]
    public async Task ExistingFilesInExportAndExtractionDirectoriesCannotBeOverwritten()
    {
        await Pair();
        var version = Assert.Single((await a.CatalogAsync()).Items).Version;
        var zip = Path.Join(cloud, version.ArchiveFileId);
        Assert.Equal("occupied", Assert.Throws<IOException>(() => FileTree.Extract(version, zip, left)).Message);
        var target = Directory.CreateDirectory(Path.Join(root, "extra")).FullName;
        Write(target, "original", "external");
        Assert.Equal("copy", Assert.Throws<IOException>(() => FileTree.Copy(left, target, version.Files)).Message);
        Assert.Equal("original", Read(target, "external"));
        var fake = version.Files.Single() with { Sha256 = new string('1', 64) };
        var inconsistent = version with { Files = [fake], TreeSha256 = Format.Tree([fake]) };
        Assert.Equal("hash", Assert.Throws<InvalidDataException>(() => FileTree.Extract(inconsistent, zip, Path.Join(root, "extracted"))).Message);
        Assert.Equal("common", Read(left));
    }

    [Fact]
    public async Task StorageRejectsUnsafeIdentifiersOversizeManifestsAndArchiveCollisions()
    {
        Assert.Throws<InvalidOperationException>(() => da.Binding(account, Guid.NewGuid()));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.Find("../outside", default));
        using (var f = File.Create(Path.Join(cloud, "huge"))) f.SetLength(Format.MaxJson + 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.Manifest("huge", default));
        await Pair();
        var all = await store.List(default);
        var manifest = all.Single(o => o.Manifest);
        var archive = all.Single(o => !o.Manifest);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.Trash(manifest, default));
        var changed = archive with { Digest = new string('2', 64) };
        await Assert.ThrowsAsync<InvalidDataException>(() => store.Put(changed, "archive", left, default));
        Assert.Equal(archive.Digest, FileTree.HashFile(Path.Join(cloud, archive.Id)));
        Assert.True(File.Exists(Path.Join(cloud, manifest.Id)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65537)]
    public void ClientConfigurationSizeIsBounded(int bytes)
    {
        var path = Path.Join(root, "client.json");
        File.WriteAllBytes(path, new byte[bytes]);
        Assert.False(ClientConfig.IsConfigured(path));
        Assert.Equal("oauth", Assert.Throws<InvalidDataException>(() => ClientConfig.Load(path)).Message);
    }
}

public partial class DriveTests
{
    [Fact]
    public async Task UntrustedFolderIdentifierCannotStartAnUpload()
    {
        var file = new ObjectInfo("archive", Guid.NewGuid(), Guid.NewGuid(), false, 3);
        var drive = Make(req => req.Method == HttpMethod.Get ? Json(new { }, 404) : Json(new { id = "invalid/path" }));
        await Assert.ThrowsAsync<InvalidDataException>(() => drive.Put(file, "Work 1 !", "", default));
    }

    [Fact]
    public async Task StreamingManifestCannotBypassByteLimitWithFalseLength()
    {
        var drive = Make(_ =>
        {
            var body = new ByteArrayContent(new byte[Format.MaxJson + 1]);
            body.Headers.ContentLength = 5;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = body };
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => drive.Manifest("version", default));
    }

    [Fact]
    public async Task AbsoluteRetryAfterIsHonouredBeforeRetry()
    {
        var calls = 0;
        var drive = Make(_ =>
        {
            if (++calls == 2) return Json(new { files = Array.Empty<object>() });
            var result = Json(new { }, 503);
            result.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(1));
            return result;
        });
        var waited = TimeSpan.Zero;
        drive.Delay = (delay, _) => { waited = delay; return Task.CompletedTask; };
        Assert.Empty(await drive.List(default));
        Assert.InRange(waited.TotalSeconds, 50, 61);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(503, Status.Offline)]
    [InlineData(400, Status.Auth)]
    [InlineData(200, Status.Auth)]
    public async Task InvalidGrantAndMissingAccessTokenCannotReplaceSavedSession(int code, Status expected)
    {
        var vault = new OAuthTests.MemoryVault();
        vault.Write("ref", "saved");
        using var client = new HttpClient(new Fake(_ => Json(new { access_token = (string?)null, expires_in = 3600 }, code)));
        var oauth = new OAuth(client, new("id", "sample"), vault);
        oauth.Load(new("test", "ref"));
        Assert.Equal(expected, (await Assert.ThrowsAsync<SyncFailure>(() => oauth.Token(false, default))).Status);
        Assert.Equal("saved", vault.Value);
        await oauth.Logout(false, default);
        Assert.Null(vault.Value);
        await oauth.Logout(true, default);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task LoginWithoutRefreshTokenHandlesSavedAndTemporarySessions(bool invalidUser, bool stored)
    {
        var vault = new OAuthTests.MemoryVault();
        if (stored) vault.Write("ref", "previous");
        using var client = new HttpClient(new Fake(req => req.Method == HttpMethod.Post
            ? Json(new { access_token = "one", expires_in = 3600 })
            : Json(new { user = new { permissionId = invalidUser ? "../invalid" : "test" } })));
        var oauth = new OAuth(client, new("id", "sample"), vault);
        using var callback = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<string>? reply = null;
        var login = oauth.Login(deadline.Token, url =>
        {
            var args = HttpUtility.ParseQueryString(new Uri(url).Query);
            var redirect = new Uri(args["redirect_uri"]!);
            Assert.Equal("127.0.0.1", redirect.Host);
            reply = callback.GetStringAsync(redirect + "?state=" + args["state"] + "&code=test", deadline.Token);
        });
        if (invalidUser)
        {
            Assert.Equal(Status.Auth, (await Assert.ThrowsAsync<SyncFailure>(() => login)).Status);
            Assert.Null(oauth.User);
        }
        else
        {
            await login;
            Assert.Equal(stored, oauth.Persistent);
            Assert.Equal("test", oauth.User!.PermissionId);
            Assert.Equal("one", await oauth.Token(false, default));
            await oauth.Logout(true, default);
        }
        Assert.Equal("Return to Cross Platform Cloud Sync.", await reply!);
    }
}
