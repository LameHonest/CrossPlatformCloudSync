using System.Net;
using System.Net.Http.Headers;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public partial class DriveTests
{
    static object Metadata(ObjectInfo f, bool trashed = false) => new
    {
        id = f.Id,
        size = f.Size.ToString(),
        sha256Checksum = f.Digest,
        trashed,
        appProperties = new { gsApp = "gamesync-v1", gsKind = f.Manifest ? "json" : "zip", gsGame = f.FolderId, gsSnapshot = f.Snapshot }
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingRemoteHashTriggersDownloadAndVerification(bool corrupt)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Join(root.FullName, "local");
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            var info = new ObjectInfo("id", Guid.NewGuid(), Guid.NewGuid(), false, 3, FileTree.HashFile(path));
            int downloads = 0;
            var drive = Make(req =>
            {
                if (!req.RequestUri!.Query.Contains("alt=media")) return Json(Metadata(info with { Digest = null }));
                downloads++;
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, corrupt ? (byte)4 : (byte)3]) };
            });
            if (corrupt) Assert.Equal(Status.Incomplete, (await Assert.ThrowsAsync<SyncFailure>(() => drive.Put(info, "sync", path, default))).Status);
            else await drive.Put(info, "sync", path, default);
            Assert.Single(root.GetFiles());
            Assert.Equal(1, downloads);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task TrashOnlyPatchesAnUnchangedArchive()
    {
        var file = new ObjectInfo("id", Guid.NewGuid(), Guid.NewGuid(), false, 5);
        int patches = 0;
        var drive = Make(req =>
        {
            if (req.Method == HttpMethod.Get) return Json(Metadata(file));
            Assert.Equal(HttpMethod.Patch, req.Method);
            Assert.EndsWith("/id", req.RequestUri!.AbsolutePath);
            patches++;
            return Json(new { });
        });
        await Assert.ThrowsAsync<SyncFailure>(() => drive.Trash(file with { Manifest = true }, default));
        await Assert.ThrowsAsync<SyncFailure>(() => drive.Trash(file with { Size = 99 }, default));
        Assert.Equal(0, patches);
        await drive.Trash(file, default);
        Assert.Equal(1, patches);
    }

    [Fact]
    public async Task DriveRejectsInvalidPaginationIdsAndContents()
    {
        var file = new ObjectInfo("id", Guid.NewGuid(), Guid.NewGuid(), false, 5);
        await Assert.ThrowsAsync<SyncFailure>(() => Make(_ => Json(new { files = Array.Empty<object>(), nextPageToken = "loop" })).List(default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Make(_ => Json(new { ids = new[] { "x", "x" } })).Allocate(default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Make(_ => Json(new { ids = new[] { "x" } })).Allocate(default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Make(_ => Json(new { ids = new[] { "x", "a/b" } })).Allocate(default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Make(_ => throw new InvalidOperationException()).Find("a/b", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Make(_ => Json(new { id = "a", appProperties = new { gsApp = "unknown" } })).Find("a", default));
        await Assert.ThrowsAsync<SyncFailure>(() => Make(_ => Json(new { id = "a", appProperties = new { gsApp = "gamesync-v1", gsKind = "unknown", gsGame = file.FolderId } })).Find("a", default));
        Assert.Null(await Make(_ => Json(Metadata(file, true))).Find(file.Id, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Make(_ =>
            new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Format.MaxJson + 1]) }).Manifest("file", default));
        await Assert.ThrowsAsync<SyncFailure>(() => Make(_ => Json(Metadata(file))).Put(file with { Size = 10 }, "files", "", default));
    }

    [Theory]
    [InlineData("http://files.googleapis.com/session")]
    [InlineData("https://tokens.invalid/session")]
    [InlineData("https://files.googleapis.com:8080/session")]
    [InlineData("/session")]
    [InlineData(null)]
    public async Task SessionDestinationMustBeTrustedBeforeSendingData(string? destination)
    {
        var file = new ObjectInfo("id", Guid.NewGuid(), Guid.NewGuid(), false, 5);
        var drive = Make(req =>
        {
            if (req.Method == HttpMethod.Get) return Json(new { }, 404);
            Assert.Equal(HttpMethod.Post, req.Method);
            var result = Json(new { id = "folder" });
            if (destination != null) result.Headers.Location = new Uri(destination, UriKind.RelativeOrAbsolute);
            return result;
        });
        Assert.Equal("location", (await Assert.ThrowsAsync<InvalidDataException>(() => drive.Put(file, "files", "", default))).Message);
    }

    [Theory]
    [InlineData(404, 1)]
    [InlineData(308, 4)]
    [InlineData(503, 4)]
    public async Task ExpiredOrStalledSessionNeverReportsSuccess(int code, int expectedAttempts)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "abc");
            var file = new ObjectInfo("id", Guid.NewGuid(), Guid.NewGuid(), true, 3, FileTree.HashFile(path));
            int attempts = 0;
            var drive = Make(req =>
            {
                if (req.Method == HttpMethod.Get) return Json(new { }, 404);
                if (req.Method == HttpMethod.Post)
                {
                    var start = Json(new { id = "folder" });
                    start.Headers.Location = new Uri("https://www.googleapis.com/session");
                    return start;
                }
                attempts++;
                return Json(new { }, code);
            });
            var error = await Assert.ThrowsAsync<SyncFailure>(() => drive.Put(file, "files", path, default));
            Assert.Equal(code == 503 ? Status.Offline : Status.Checking, error.Status);
            Assert.Equal(expectedAttempts, attempts);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RetryAfterAndConnectionFailuresAreBounded()
    {
        int calls = 0;
        var delays = new List<TimeSpan>();
        var drive = Make(_ =>
        {
            calls++;
            var response = Json(new { }, 429);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(40));
            return response;
        });
        drive.Delay = (duration, _) => { delays.Add(duration); return Task.CompletedTask; };
        Assert.Equal(Status.Rate, (await Assert.ThrowsAsync<SyncFailure>(() => drive.List(default))).Status);
        Assert.Equal(4, calls);
        Assert.Equal(3, delays.Count);
        Assert.All(delays, d => Assert.Equal(TimeSpan.FromSeconds(40), d));
        var unavailable = Make(_ => throw new HttpRequestException());
        Assert.Equal(Status.Offline, (await Assert.ThrowsAsync<SyncFailure>(() => unavailable.List(default))).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForcedRefreshRotatesStorageAndRevokeAlwaysClearsIt(bool failed)
    {
        var vault = new Memory();
        int count = 0;
        using var client = new HttpClient(new Fake(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/revoke") return Json(new { }, failed ? 400 : 200);
            count++;
            return Json(new { access_token = "issued" + count, refresh_token = "rotated" + count, expires_in = 3600 });
        }));
        var oauth = new OAuth(client, new("sample", "placeholder"), vault);
        oauth.Load(new("test", "test"));
        Assert.Equal("issued1", await oauth.Token(false, default));
        Assert.Equal("issued1", await oauth.Token(false, default));
        Assert.Equal("issued2", await oauth.Token(true, default));
        Assert.Equal("rotated2", vault.Value);
        if (failed) await Assert.ThrowsAsync<HttpRequestException>(() => oauth.Logout(true, default));
        else await oauth.Logout(true, default);
        Assert.Null(vault.Value);
        Assert.Null(oauth.User);
        Assert.False(oauth.Persistent);
        await Assert.ThrowsAsync<SyncFailure>(() => oauth.Token(false, default));
        Assert.Throws<SyncFailure>(() => oauth.Load(new("test", "test")));
    }

    [Fact]
    public void MalformedCallbackIsRejectedBeforeTokenExchange()
    {
        foreach (string path in new[] { "/", "/?code=a", "/?state=abc", "/?state=abc&code=" + new string('x', 8192) })
            Assert.Throws<InvalidDataException>(() => OAuth.ParseCallback(path, "abc"));
        Assert.Equal("ok", OAuth.ParseCallback("/?code=ok&state=abc", "abc"));
    }
}
