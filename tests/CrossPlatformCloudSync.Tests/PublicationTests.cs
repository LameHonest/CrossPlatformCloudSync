using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Web;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    async Task<Pending> InterruptAfterPublication()
    {
        Write(left, "staged");
        a.Checkpoint = step => { if (step == "published") throw new IOException("interrupted"); };
        await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        a.Checkpoint = _ => { };
        return Assert.Single(da.All<Pending>(StateTable.PendingOperation));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("incorrect")]
    [InlineData("archive")]
    [InlineData("details")]
    public async Task PublicationConfirmationRechecksEveryIdentity(string field)
    {
        var p = await InterruptAfterPublication();
        var altered = field switch
        {
            "missing" => p with { JsonId = "unknown" },
            "incorrect" => p with { Version = p.Version with { ArchiveSha256 = new string('0', 64) } },
            "details" => p with { Version = p.Version with { DeviceName = "unexpected device" } },
            _ => p with { Version = p.Version with { ArchiveFileId = "other" } }
        };
        da.Set(StateTable.PendingOperation, account, folderId, altered);
        var error = await Assert.ThrowsAsync<SyncFailure>(() => a.Sync(folderId));
        Assert.Equal(Status.Incomplete, error.Status);
        Assert.Null(da.Binding(account, folderId).Base);
        Assert.Single(da.All<Pending>(StateTable.PendingOperation));
        Assert.Equal("staged", Read(left));
        da.Set(StateTable.PendingOperation, account, folderId, p);
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        Assert.Equal(p.Version.SnapshotId, da.Binding(account, folderId).Base);
        Assert.Empty(da.All<Pending>(StateTable.PendingOperation));
        Assert.Equal(2, (await store.List(default)).Length);
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("snapshot")]
    [InlineData("folder")]
    public async Task UnlistedObjectWithAnotherIdentityCannotConfirmAPublication(string field)
    {
        var p = await InterruptAfterPublication();
        var info = (await store.Find(p.JsonId, default))!;
        var altered = field switch
        {
            "kind" => info with { Manifest = false },
            "snapshot" => info with { Snapshot = Guid.NewGuid() },
            _ => info with { FolderId = Guid.NewGuid() }
        };
        File.WriteAllText(Path.Join(cloud, info.Id + ".meta"), JsonSerializer.Serialize(altered));
        var replica = new SyncEngine(da, account, new Listing(cloud, _ => []));
        Assert.Equal(Status.Incomplete, (await Assert.ThrowsAsync<SyncFailure>(() => replica.Sync(folderId))).Status);
        Assert.Single(da.All<Pending>(StateTable.PendingOperation));
        Assert.Null(da.Binding(account, folderId).Base);
        Assert.Equal("staged", Read(left));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateArchiveAndSnapshotIdsCannotEnterCache(bool reuseArchive)
    {
        var p = await InterruptAfterPublication();
        var conflicting = reuseArchive
            ? p.Version with { SnapshotId = Guid.NewGuid() }
            : p.Version with { ArchiveFileId = "other" };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(conflicting, Format.Json);
        var path = Path.Join(root, "copy.json");
        File.WriteAllBytes(path, bytes);
        await store.Put(new ObjectInfo("othermanifest", folderId, conflicting.SnapshotId, true, bytes.Length, FileTree.HashFile(path)), "copy", path, default);
        Assert.Equal("duplicate", (await Assert.ThrowsAsync<InvalidDataException>(() => b.CatalogAsync())).Message);
        Assert.Empty(db.All<Known>(StateTable.KnownSnapshot));
        Assert.Empty(Directory.GetFiles(right));
    }

    [Fact]
    public async Task ANewLocalEditWhileFinalizingAConfirmedUploadStaysQueued()
    {
        var p = await InterruptAfterPublication();
        Write(left, "next revision");
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Equal(p.Version.SnapshotId, da.Binding(account, folderId).Base);
        Assert.Equal("next revision", Read(left));
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal("next revision", Read(right));
        Assert.Equal(2, (await a.CatalogAsync()).Items.Length);
    }

    [Fact]
    public async Task ANewerCloudVersionWhileFinalizingUploadIsNotOverwritten()
    {
        var p = await InterruptAfterPublication();
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Write(right, "second device");
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Equal(p.Version.SnapshotId, da.Binding(account, folderId).Base);
        Assert.Equal("staged", Read(left));
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        Assert.Equal("second device", Read(left));
        Assert.Equal(2, (await a.CatalogAsync()).Items.Length);
    }

    [Fact]
    public async Task StaleReviewIsRejectedWhenTheBindingMovesToAnIdenticalFolder()
    {
        await Pair();
        var review = a.Inspect(folderId, await a.CatalogAsync());
        var moved = Directory.CreateDirectory(Path.Join(root, "moved")).FullName;
        Write(moved, "common");
        da.Save(review.Binding with { Root = moved });
        Assert.Equal(Status.Busy, (await Assert.ThrowsAsync<SyncFailure>(() => a.Choose(review, null))).Status);
        da.Save(review.Binding with { Rules = ["*.tmp"] });
        Assert.Equal(Status.Busy, (await Assert.ThrowsAsync<SyncFailure>(() => a.Choose(review, null))).Status);
        Assert.Single((await a.CatalogAsync()).Items);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangingOnlyTheBaseInvalidatesAReviewEvenIfBothTreesMatch(bool reset)
    {
        await Pair();
        var review = a.Inspect(folderId, await a.CatalogAsync());
        da.Save(review.Binding with { Base = reset ? null : Guid.NewGuid() });
        Assert.Equal(Status.Busy, (await Assert.ThrowsAsync<SyncFailure>(() => a.Choose(review, null))).Status);
        Assert.Equal("common", Read(left));
        Assert.Single((await a.CatalogAsync()).Items);
    }

    [Fact]
    public async Task PendingUploadCannotPublishAgainstAChangedBase()
    {
        await Pair();
        Write(left, "pending");
        a.Checkpoint = stage => { if (stage == "uploaded") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        var old = da.Binding(account, folderId);
        da.Save(old with { Base = null, Tree = null });
        Assert.Equal(Status.Queued, await a.Sync(folderId));
        Assert.Empty(da.All<Pending>(StateTable.PendingOperation));
        Assert.Equal("pending", Read(left));
        Assert.Equal("common", Read(right));
        Assert.Single((await a.CatalogAsync()).Items);
    }

    [Fact]
    public async Task SimultaneousFirstPublicationsRemainIndependentUntilReviewed()
    {
        var p = await InterruptAfterPublication();
        var other = new SyncEngine(db, account, new Delay(cloud, p.Version.SnapshotId));
        Write(right, "published by another device");
        Assert.Equal(Status.Synced, await other.Sync(folderId));
        Assert.Equal(Status.Conflict, await a.Sync(folderId));
        Assert.Equal(2, (await a.CatalogAsync()).Graph(folderId).Heads.Length);
        Assert.Equal("staged", Read(left));
        Assert.Equal("published by another device", Read(right));
    }

    [Fact]
    public async Task HistoricalMasksRetainFilesThatWereOutsideTheRestoredVersion()
    {
        a.Bind(folderId, "Documents", left, masks: ["*.txt"]);
        Write(left, "original");
        Write(left, "private", "draft.txt");
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        var old = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Synced, await a.ChangeMasks(old, [], FileTree.Scan(left, []), false));
        Write(left, "revision");
        Write(left, "latest", "draft.txt");
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        var current = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Synced, await a.Choose(current, old.Graph.Tips.Single(), true));
        Assert.Equal("original", Read(left));
        Assert.Equal("latest", Read(left, "draft.txt"));
        Assert.Empty(da.Binding(account, folderId).Patterns);
    }

    [Fact]
    public async Task ExpandingAnEmptyRuleSelectionCannotClearLiveCloudData()
    {
        await Pair();
        var review = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Empty, await a.ChangeMasks(review, ["*.sav"], [], false));
        Assert.Empty(da.Binding(account, folderId).Patterns);
        Assert.Single((await store.List(default)), item => item.Manifest);
        Assert.Equal("common", Read(left));
    }
}

public partial class DriveTests
{
    [Theory]
    [InlineData("POST / HTTP/1.1")]
    [InlineData("GET /")]
    public async Task InvalidLoopbackRequestsStopBeforeTokenExchange(string line)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var http = new HttpClient(new Fake(_ => throw new InvalidOperationException("Unexpected token exchange.")));
        var oauth = new OAuth(http, new("fake", "test"), new Memory());
        async Task Send(string address)
        {
            var query = HttpUtility.ParseQueryString(new Uri(address).Query);
            var endpoint = new Uri(query["redirect_uri"]!);
            Assert.Equal("127.0.0.1", endpoint.Host);
            using var socket = new TcpClient();
            await socket.ConnectAsync(endpoint.Host, endpoint.Port, deadline.Token);
            using var stream = socket.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n\r\n"), deadline.Token);
            await stream.CopyToAsync(Stream.Null, deadline.Token);
        }
        Task? response = null;
        await Assert.ThrowsAsync<InvalidDataException>(() => oauth.Login(deadline.Token, url => response = Send(url)));
        await response!;
        Assert.Null(oauth.User);
        Assert.False(oauth.Persistent);
    }
}
