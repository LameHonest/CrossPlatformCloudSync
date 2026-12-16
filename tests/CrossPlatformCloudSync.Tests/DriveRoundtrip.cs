using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    // An HTTP boundary shared by independent desktop installations. No Drive client objects are shared.
    internal class TestDrive : HttpMessageHandler
    {
        readonly Dictionary<string, JsonElement> metadata = [];
        readonly Dictionary<string, byte[]> blobs = [];
        static HttpResponseMessage Response(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(body) };
        public string[] RootNames => metadata.Values
            .Where(m => m.GetProperty("appProperties").GetProperty("gsKind").GetString() == "root")
            .Select(m => m.GetProperty("name").GetString()!).ToArray();
        public void SeedLegacyRoot() => metadata["legacy"] = JsonSerializer.SerializeToElement(new
        {
            name = "GameSync",
            appProperties = new { gsApp = "gamesync-v1", gsKind = "root" }
        });
        public int Revocations { get; private set; }
        public bool Offline { get; set; }
        public int Conflicts { get; private set; }
        public int Manifests => metadata.Values.Count(m => m.GetProperty("appProperties").GetProperty("gsKind").GetString() == "json");
        public int Zips => blobs.Count - Manifests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException();
            var url = req.RequestUri!;
            if (url.Host == "oauth2.googleapis.com")
            {
                Assert.Equal(HttpMethod.Post, req.Method);
                if (url.AbsolutePath == "/revoke") { Revocations++; return Response(new { }); }
                Assert.Equal("/token", url.AbsolutePath);
                return Response(new { access_token = "issued", refresh_token = "synthetic", expires_in = 3600 });
            }
            Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
            string path = url.AbsolutePath;
            string id = path.Split('/').Last();
            Assert.Equal("www.googleapis.com", url.Host);
            if (id == "about") return Response(new { user = new { permissionId = account } });
            if (id == "generateIds") return Response(new { ids = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") } });
            if (req.Method == HttpMethod.Post)
            {
                var body = await req.Content!.ReadFromJsonAsync<JsonElement>(ct);
                if (path.StartsWith("/upload/"))
                {
                    id = body.GetProperty("id").GetString()!;
                    metadata[id] = body;
                    var init = Response(new { });
                    init.Headers.Location = new Uri("https://www.googleapis.com/session/" + id);
                    return init;
                }
                id = Guid.NewGuid().ToString("N");
                metadata[id] = body;
                return Response(new { id });
            }
            if (req.Method == HttpMethod.Patch)
            {
                var patch = await req.Content!.ReadFromJsonAsync<JsonElement>(ct);
                Assert.True(patch.GetProperty("trashed").GetBoolean());
                Assert.Equal("zip", metadata[id].GetProperty("appProperties").GetProperty("gsKind").GetString());
                Assert.True(blobs.Remove(id));
                Assert.True(metadata.Remove(id));
                return Response(new { });
            }
            if (req.Method == HttpMethod.Put)
            {
                var content = await req.Content!.ReadAsByteArrayAsync(ct);
                Assert.Equal(content.Length, req.Content.Headers.ContentRange!.Length);
                blobs.Add(id, content);
                if (Conflicts++ == 0) return Response(new { }, HttpStatusCode.Conflict);
                return Response(new { id });
            }
            object Info(string key)
            {
                var tags = metadata[key].GetProperty("appProperties");
                return blobs.TryGetValue(key, out var bytes) ?
                    new { id = key, appProperties = tags, size = bytes.Length.ToString(), sha256Checksum = Format.Digest(new MemoryStream(bytes)) } :
                    new { id = key, appProperties = tags };
            }
            if (id == "files") return Response(new { files = metadata.Keys.Select(Info).ToArray() });
            if (!metadata.ContainsKey(id)) return Response(new { }, HttpStatusCode.NotFound);
            if (url.Query.Contains("alt=media")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(blobs[id]) };
            return Response(Info(id));
        }
    }
    [Fact]
    public async Task ReusesLegacyRootForDocuments()
    {
        using var google = new TestDrive();
        google.SeedLegacyRoot();
        using var http = new HttpClient(google, false);
        var one = new SyncEngine(da, account, new GoogleDriveStore(http, (_, _) => Task.FromResult("first"), account));
        var two = new SyncEngine(db, account, new GoogleDriveStore(http, (_, _) => Task.FromResult("second"), account));
        Write(left, "Document contents", "Drafts/report.md");
        Assert.Equal(Status.Synced, await one.Sync(folderId));
        Assert.Equal(Status.Synced, await two.Sync(folderId));
        Assert.Equal("Document contents", Read(right, "Drafts/report.md"));
        Assert.Equal("GameSync", Assert.Single(google.RootNames));
    }

    [Fact]
    public async Task T06_HttpRoundtrip()
    {
        using var google = new TestDrive();
        using var pc = new HttpClient(google, false);
        using var deck = new HttpClient(google, false);
        var one = new SyncEngine(da, account, new GoogleDriveStore(pc, (_, _) => Task.FromResult("device1"), account));
        var two = new SyncEngine(db, account, new GoogleDriveStore(deck, (_, _) => Task.FromResult("device2"), account));
        Write(left, "PC-1");
        Assert.Equal(Status.Synced, await one.Sync(folderId));
        Assert.Equal(Status.Synced, await two.Sync(folderId));
        Assert.Equal("PC-1", Read(right));
        Write(right, "DECK-2");
        await two.Sync(folderId); await one.Sync(folderId);
        Assert.Equal("DECK-2", Read(left));
        Assert.Equal("Cross Platform Cloud Sync", Assert.Single(google.RootNames));
        Assert.Equal(2, google.Manifests); Assert.Equal(2, google.Zips);
        var wrong = new GoogleDriveStore(pc, (_, _) => Task.FromResult("device1"), "other");
        Assert.Equal(Status.Auth, (await Assert.ThrowsAsync<SyncFailure>(() => wrong.List(default))).Status);
    }
}
