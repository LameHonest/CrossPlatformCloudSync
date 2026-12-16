using System.Net;
using System.Net.Http.Json;
using System.Web;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Integration")]
public partial class DriveTests
{
    class Fake(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(handler(request));
    }
    static HttpResponseMessage Json(object value, int code = 200) => new((HttpStatusCode)code) { Content = JsonContent.Create(value) };
    static GoogleDriveStore Make(Func<HttpRequestMessage, HttpResponseMessage> handler) => new(new HttpClient(new Fake(handler)),
        (_, _) => Task.FromResult("fake"))
    { Delay = (_, _) => Task.CompletedTask };
    [Theory]
    [InlineData(401, "invalid_grant", Status.Auth, 2)]
    [InlineData(403, "storageQuotaExceeded", Status.Quota, 1)]
    [InlineData(403, "userRateLimitExceeded", Status.Rate, 4)]
    [InlineData(403, "forbidden", Status.Denied, 1)]
    [InlineData(404, "missing", Status.Incomplete, 1)]
    [InlineData(429, "", Status.Rate, 4)]
    [InlineData(503, "", Status.Offline, 4)]
    public async Task T12_Status(int code, string error, Status expected, int total)
    {
        int count = 0;
        var drive = Make(_ => { count++; return Json(new { error }, code); });
        var failure = await Assert.ThrowsAsync<SyncFailure>(() => drive.List(default));
        Assert.Equal(expected, failure.Status); Assert.Equal(total, count);
    }
    [Fact]
    public async Task T14_Pages()
    {
        var folderId = Guid.NewGuid();
        object Root(string name) => new { id = name, appProperties = new { gsApp = "gamesync-v1", gsKind = "root" } };
        object Item(string name) => new { id = name, size = "10", appProperties = new { gsApp = "gamesync-v1", gsKind = "json", gsGame = folderId, gsSnapshot = Guid.NewGuid() } };
        int pages = 0;
        var drive = Make(req =>
        {
            Assert.Contains("trashed=false", Uri.UnescapeDataString(req.RequestUri!.Query));
            return ++pages switch
            {
                1 => Json(new { files = new[] { Root("one"), Item("first") }, nextPageToken = "abc" }),
                2 => Json(new { files = Array.Empty<object>(), nextPageToken = "def" }),
                _ => Json(new { files = new[] { Root("two"), Item("last") } })
            };
        });
        Assert.Equal(2, (await drive.List(default)).Length);
        Assert.Equal(3, pages);
        await Assert.ThrowsAsync<SyncFailure>(() => Make(_ => Json(new { incompleteSearch = true })).List(default));
    }
    [Fact]
    public async Task T06_Resumable()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, new byte[3000000]);
            var file = new ObjectInfo("known", Guid.NewGuid(), Guid.NewGuid(), false, 3000000, FileTree.HashFile(path));
            int puts = 0;
            var drive = Make(req =>
            {
                if (req.Method == HttpMethod.Get)
                    return puts == 0 ? Json(new { }, 404) : Json(new
                    {
                        id = "known",
                        size = "3000000",
                        sha256Checksum = file.Digest,
                        appProperties = new { gsApp = "gamesync-v1", gsKind = "zip", gsGame = file.FolderId, gsSnapshot = file.Snapshot }
                    });
                if (req.Method == HttpMethod.Post)
                {
                    var response = Json(new { id = "folder" });
                    response.Headers.Location = new Uri("https://www.googleapis.com/session");
                    return response;
                }
                var range = req.Content!.Headers.ContentRange!;
                switch (++puts)
                {
                    case 1: throw new HttpRequestException();
                    case 2:
                        Assert.Null(range.From);
                        var resume = Json(new { }, 308);
                        resume.Headers.TryAddWithoutValidation("Range", "bytes=0-1048575");
                        return resume;
                    default: Assert.Equal(1048576, range.From); return Json(new { });
                }
            });
            await drive.Put(file, "game", path, default);
            Assert.Equal(3, puts);
            await drive.Put(file, "game", path, default);
            Assert.Equal(3, puts);
            await Assert.ThrowsAsync<SyncFailure>(() => drive.Put(file with { Digest = "wrong" }, "game", path, default));
        }
        finally { File.Delete(path); }
    }
    class Memory(bool fail = false) : ICredentialVault
    {
        public string? Value = "original";
        public void Delete(string id) => Value = null;
        public string? Read(string id) => Value;
        public void Write(string id, string token) => Value = fail ? throw new IOException() : token;
    }
    [Fact]
    public async Task T12_Refresh()
    {
        var vault = new Memory();
        var auth = new OAuth(new(new Fake(_ => Json(new { access_token = "access", expires_in = 3600 }))), new("id", "secret"), vault);
        auth.Load(new("test", "test"));
        Assert.Equal("access", await auth.Token(false, default));
        Assert.Equal("original", vault.Value);
        await auth.Logout(false, default);
        Assert.Null(vault.Value);
        var revoked = new OAuth(new(new Fake(_ => Json(new { error = "invalid_grant" }, 400))), new("id", "secret"), new Memory());
        revoked.Load(new("test", "test"));
        await Assert.ThrowsAsync<SyncFailure>(() => revoked.Token(false, default));
    }
    [Fact]
    public async Task T12_LoginSession()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", OAuth.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        Assert.Throws<InvalidDataException>(() => OAuth.ParseCallback("/?code=x&state=bad", "expected"));
        var auth = new OAuth(new(new Fake(req => req.Method == HttpMethod.Get ? Json(new { user = new { permissionId = "userA" } }) :
            Json(new { access_token = "access", refresh_token = "refresh", expires_in = 3600 }))), new("id", "secret"), new Memory(true));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var browser = new HttpClient(new HttpClientHandler { UseProxy = false });
        Task<string>? callback = null;
        await auth.Login(stop.Token, url =>
        {
            var p = HttpUtility.ParseQueryString(new Uri(url).Query);
            Assert.Equal(OAuth.Scope, p["scope"]);
            Assert.Equal("S256", p["code_challenge_method"]);
            callback = browser.GetStringAsync(p["redirect_uri"] + "?state=" + p["state"] + "&code=synthetic", stop.Token);
        });
        await callback!;
        Assert.False(auth.Persistent);
        Assert.Equal("userA", auth.User!.PermissionId);
    }
}
