using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public sealed class GoogleDriveStore(HttpClient http, Func<bool, CancellationToken, Task<string>> token, string? expectedAccount = null) : IVersionStore
{
    const string Api = "https://www.googleapis.com/drive/v3/";
    const string Upload = "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable";
    const string Fields = "id,size,trashed,appProperties,sha256Checksum";
    // Stable wire identifier shared by all releases, independent of the visible root name.
    const string App = "gamesync-v1";
    readonly Dictionary<Guid, string> folders = [];
    bool verified;
    readonly Dictionary<string, Uri> sessions = [];
    readonly DriveTransport transport = new(http, token);
    public Func<TimeSpan, CancellationToken, Task> Delay
    {
        get => transport.Delay;
        set => transport.Delay = value;
    }

    static string FileUrl(string id) => Format.Id(id) ? Api + "files/" + id : throw new InvalidDataException();
    static async Task<JsonElement> Read(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    public async Task<string> Permission(CancellationToken ct)
    {
        using var response = await transport.SendAsync(() => new(HttpMethod.Get, Api + "about?fields=user(permissionId)"), ct);
        return (await Read(response, ct)).GetProperty("user").GetProperty("permissionId").GetString()!;
    }
    public async Task<string[]> Allocate(CancellationToken ct)
    {
        using var res = await transport.SendAsync(() => new(HttpMethod.Get, Api + "files/generateIds?count=2&space=drive&type=files"), ct);
        var ids = (await Read(res, ct)).GetProperty("ids").EnumerateArray().Select(i => i.GetString()!).ToArray();
        if (ids.Length != 2 || ids[0] == ids[1] || !ids.All(Format.Id)) throw new InvalidDataException();
        return ids;
    }
    ObjectInfo? Parse(JsonElement e)
    {
        if (e.TryGetProperty("trashed", out var deleted) && deleted.GetBoolean()) return null;
        string id = e.GetProperty("id").GetString()!;
        var tags = e.GetProperty("appProperties");
        if (!Format.Id(id) || tags.GetProperty("gsApp").GetString() != App) throw new InvalidDataException();
        string kind = tags.GetProperty("gsKind").GetString()!;
        var folderId = kind == "root" ? Guid.Empty : tags.GetProperty("gsGame").GetGuid();
        if (kind is "root" or "game")
        {
            folders.TryAdd(folderId, id);
            return null;
        }
        if (kind is not ("json" or "zip")) throw new SyncFailure(Status.Incomplete);
        return new(id, folderId, tags.GetProperty("gsSnapshot").GetGuid(), kind == "json",
            long.Parse(e.GetProperty("size").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            e.TryGetProperty("sha256Checksum", out var sha) ? sha.GetString() : null);
    }
    public async Task<ObjectInfo[]> List(CancellationToken ct)
    {
        if (!verified && expectedAccount != null)
        {
            if (await Permission(ct) != expectedAccount) throw new SyncFailure(Status.Auth);
            verified = true;
        }
        folders.Clear();
        List<ObjectInfo> result = [];
        HashSet<string> seen = [];
        string q = Uri.EscapeDataString("trashed=false and appProperties has { key='gsApp' and value='" + App + "' }");
        string baseUrl = Api + "files?spaces=drive&pageSize=1000&q=" + q + "&fields=nextPageToken,incompleteSearch,files(" + Fields + ")";
        string? page = null;
        do
        {
            string url = baseUrl + (page == null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
            using var response = await transport.SendAsync(() => new(HttpMethod.Get, url), ct);
            var data = await Read(response, ct);
            if (data.TryGetProperty("incompleteSearch", out var inc) && inc.GetBoolean()) throw new SyncFailure(Status.Incomplete);
            foreach (var item in data.GetProperty("files").EnumerateArray()) if (Parse(item) is { } info) result.Add(info);
            page = data.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
            if (page != null && !seen.Add(page)) throw new SyncFailure(Status.Incomplete);
        } while (page != null);
        return [.. result];
    }
    public async Task<ObjectInfo?> Find(string id, CancellationToken ct)
    {
        using var response = await transport.SendAsync(() => new(HttpMethod.Get, FileUrl(id) + "?fields=" + Fields), ct, true);
        return response.StatusCode == HttpStatusCode.NotFound ? null : Parse(await Read(response, ct));
    }
    async Task Receive(string id, Stream stream, long limit, CancellationToken ct)
    {
        using var response = await transport.SendAsync(() => new(HttpMethod.Get, FileUrl(id) + "?alt=media"), ct);
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        byte[] buffer = new byte[81920];
        int n;
        while ((n = await input.ReadAsync(buffer, ct)) > 0)
        {
            if ((limit -= n) < 0) throw new InvalidDataException();
            await stream.WriteAsync(buffer.AsMemory(0, n), ct);
        }
    }
    public async Task<byte[]> Manifest(string id, CancellationToken ct)
    {
        using var stream = new MemoryStream();
        await Receive(id, stream, Format.MaxJson, ct);
        return stream.ToArray();
    }
    public async Task Download(string id, string destination, CancellationToken ct)
    {
        await using var stream = new FileStream(destination, FileMode.CreateNew);
        await Receive(id, stream, Format.MaxZip, ct);
    }
    async Task<string> Folder(Guid folderId, string label, CancellationToken ct)
    {
        if (folders.TryGetValue(folderId, out var id)) return id;
        bool root = folderId == default;
        Dictionary<string, object> metadata = new()
        {
            ["name"] = root ? ProductInfo.Name : new string(label.Where(c => char.IsLetterOrDigit(c) || c == ' ').Take(50).ToArray()).Trim() + "-" + folderId.ToString("N")[..8],
            ["mimeType"] = "application/vnd.google-apps.folder",
            ["appProperties"] = new { gsApp = App, gsKind = root ? "root" : "game", gsGame = folderId }
        };
        if (!root) metadata["parents"] = new[] { await Folder(default, "", ct) };
        using var response = await transport.SendAsync(() => new(HttpMethod.Post, Api + "files?fields=id") { Content = JsonContent.Create(metadata) }, ct);
        id = (await Read(response, ct)).GetProperty("id").GetString()!;
        if (!Format.Id(id)) throw new InvalidDataException();
        return folders[folderId] = id;
    }
    async Task UploadFile(ObjectInfo f, string label, string path, CancellationToken ct)
    {
        string kind = f.Manifest ? "json" : "zip";
        string mime = f.Manifest ? "application/json" : "application/zip";
        bool probe = sessions.TryGetValue(f.Id, out var uri);
        if (!probe)
        {
            var metadata = new
            {
                id = f.Id,
                name = f.Snapshot + "." + kind,
                parents = new[] { await Folder(f.FolderId, label, ct) },
                appProperties = new { gsApp = App, gsKind = kind, gsGame = f.FolderId, gsSnapshot = f.Snapshot }
            };
            using var start = await transport.SendAsync(() =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, Upload) { Content = JsonContent.Create(metadata) };
                req.Headers.Add("X-Upload-Content-Type", mime);
                req.Headers.Add("X-Upload-Content-Length", f.Size.ToString());
                return req;
            }, ct);
            uri = start.Headers.Location;
            if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort ||
                !uri.Host.EndsWith(".googleapis.com", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("location");
            sessions[f.Id] = uri;
        }
        using var file = File.OpenRead(path);
        byte[] buffer = new byte[2 * 1024 * 1024];
        long offset = 0;
        int failures = 0;
        while (offset < f.Size)
        {
            int count = probe ? 0 : (int)Math.Min(buffer.Length, f.Size - offset);
            file.Position = offset;
            await file.ReadExactlyAsync(buffer.AsMemory(0, count), ct);
            try
            {
                using var res = await transport.SendAsync(() =>
                {
                    var content = new ByteArrayContent(buffer, 0, count);
                    content.Headers.ContentType = new MediaTypeHeaderValue(mime);
                    content.Headers.ContentRange = probe ? new ContentRangeHeaderValue(f.Size) :
                        new ContentRangeHeaderValue(offset, offset + count - 1, f.Size);
                    return new(HttpMethod.Put, uri) { Content = content };
                }, ct, true, true);
                if (res.StatusCode == HttpStatusCode.NotFound)
                { sessions.Remove(f.Id); throw new SyncFailure(Status.Checking); }
                if (res.IsSuccessStatusCode) break;
                long next = res.Headers.TryGetValues("Range", out var ranges) ? long.Parse(ranges.Single().Split('-')[1]) + 1 : 0;
                if (next < 0 || next > f.Size || next <= offset && !probe && ++failures > 3) throw new SyncFailure(Status.Checking);
                offset = next;
                probe = false;
            }
            catch (SyncFailure e) when (e.Status == Status.Offline && failures++ < 3)
            {
                probe = true;
                await Delay(TimeSpan.FromSeconds(failures), ct);
            }
        }
        sessions.Remove(f.Id);
    }
    public async Task Put(ObjectInfo f, string label, string path, CancellationToken ct)
    {
        var remote = await Find(f.Id, ct);
        if (remote == null)
        {
            try { await UploadFile(f, label, path, ct); }
            catch (SyncFailure e) when (e.Status == Status.Checking) { }
            remote = await Find(f.Id, ct) ?? throw new SyncFailure(Status.Checking);
        }
        if (remote with { Digest = f.Digest } != f) throw new SyncFailure(Status.Incomplete);
        if (remote.Digest == null)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                await Download(f.Id, temp, ct);
                if (FileTree.HashFile(temp) != f.Digest) throw new SyncFailure(Status.Incomplete);
            }
            finally { File.Delete(temp); }
        }
        else if (remote.Digest != f.Digest) throw new SyncFailure(Status.Incomplete);
    }
    public async Task Trash(ObjectInfo f, CancellationToken ct)
    {
        if (f.Manifest || f != await Find(f.Id, ct)) throw new SyncFailure(Status.Incomplete);
        using var res = await transport.SendAsync(() => new(HttpMethod.Patch, FileUrl(f.Id)) { Content = JsonContent.Create(new { trashed = true }) }, ct);
    }
}
