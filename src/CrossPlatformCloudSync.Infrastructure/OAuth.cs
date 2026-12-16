using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Diagnostics;
using System.Web;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public record ClientConfig(string Id, string Secret)
{
    public static ClientConfig Load(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length is 0 or > 65536) throw new InvalidDataException("oauth");
            using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.TryGetProperty("web", out _) || !root.TryGetProperty("installed", out var client))
                throw new InvalidDataException("oauth");
            var id = client.GetProperty("client_id").GetString();
            var secret = client.GetProperty("client_secret").GetString();
            if (string.IsNullOrWhiteSpace(id) || !id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) ||
                id.Any(char.IsWhiteSpace) || id.StartsWith("YOUR_", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(secret) || secret.Any(char.IsWhiteSpace) || secret.StartsWith("YOUR_", StringComparison.Ordinal))
                throw new InvalidDataException("oauth");
            // Never send secrets to endpoints read from a local file.
            return new(id, secret);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidDataException("oauth");
        }
    }

    public override string ToString() => "Google Desktop OAuth [redacted]";

    public static bool IsConfigured(string path)
    {
        try { Load(path); return true; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }
}
public sealed class OAuth(HttpClient http, ClientConfig config, ICredentialVault vault)
{
    public const string Scope = "https://www.googleapis.com/auth/drive.file";
    const string Endpoint = "https://oauth2.googleapis.com/";
    string? access, refresh;
    DateTimeOffset expires;
    public Account? User { get; private set; }
    public bool Persistent { get; private set; }
    static string Base64(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string RandomKey() => Base64(RandomNumberGenerator.GetBytes(48));
    public static string Challenge(string verifier) => Base64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    public static string ParseCallback(string url, string state)
    {
        if (!url.StartsWith("/?", StringComparison.Ordinal) || url.Length > 8192) throw new InvalidDataException();
        var query = HttpUtility.ParseQueryString(url[2..]);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(query["state"] ?? ""), Encoding.UTF8.GetBytes(state)))
            throw new InvalidDataException("state");
        if (query["error"] != null) throw new OperationCanceledException();
        var codes = query.GetValues("code");
        if (codes is not { Length: 1 } || string.IsNullOrWhiteSpace(codes[0]))
            throw new InvalidDataException("code");
        return codes[0];
    }
    public async Task Login(CancellationToken ct, Action<string>? launch = null)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromMinutes(3));
        ct = stop.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string state = RandomKey(), verifier = RandomKey(), redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var query = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = config.Id,
            ["redirect_uri"] = redirect,
            ["response_type"] = "code",
            ["scope"] = Scope,
            ["state"] = state,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = Challenge(verifier),
            ["access_type"] = "offline",
            ["prompt"] = "consent"
        });
        string url = "https://accounts.google.com/o/oauth2/v2/auth?" + await query.ReadAsStringAsync(ct);
        if (launch == null) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        else launch(url);
        using var client = await listener.AcceptTcpClientAsync(ct);
        using var stream = client.GetStream();
        var buffer = new byte[16384];
        int used = 0;
        while (used < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(used), ct);
            if (n == 0) break;
            used += n;
            if (buffer.AsSpan(0, used).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        string[] line = Encoding.ASCII.GetString(buffer, 0, used).Split("\r\n")[0].Split(' ');
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: text/plain\r\nCache-Control: no-store\r\n\r\nReturn to Cross Platform Cloud Sync."u8.ToArray(), ct);
        client.Close(); listener.Stop();
        if (line.Length != 3 || line[0] != "GET") throw new InvalidDataException();
        var code = ParseCallback(line[1], state);
        await Exchange(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = redirect }, ct);
        string id = await new GoogleDriveStore(http, Token).Permission(ct);
        if (!Format.Id(id)) throw new SyncFailure(Status.Auth);
        User = new(id, "google-" + id);
        try
        {
            refresh ??= vault.Read(User.SecretRef);
            if (refresh == null) return;
            vault.Write(User.SecretRef, refresh);
            Persistent = vault.Read(User.SecretRef) == refresh;
        }
        catch (Exception) { Persistent = false; }
    }
    public void Load(Account account)
    {
        refresh = vault.Read(account.SecretRef) ?? throw new SyncFailure(Status.Auth);
        Persistent = true; User = account;
    }
    async Task Exchange(Dictionary<string, string> body, CancellationToken ct)
    {
        body["client_id"] = config.Id;
        body["client_secret"] = config.Secret;
        using var response = await http.PostAsync(Endpoint + "token", new FormUrlEncodedContent(body), ct);
        if (!response.IsSuccessStatusCode) throw new SyncFailure((int)response.StatusCode >= 500 ? Status.Offline : Status.Auth);
        var result = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct));
        access = result.GetProperty("access_token").GetString() ?? throw new SyncFailure(Status.Auth);
        expires = DateTimeOffset.UtcNow.AddSeconds(result.GetProperty("expires_in").GetInt32() - 60);
        if (result.TryGetProperty("refresh_token", out var token) && token.GetString() is { Length: > 0 } value)
        {
            refresh = value;
            if (Persistent && User != null) vault.Write(User.SecretRef, value);
        }
    }
    public async Task<string> Token(bool force, CancellationToken ct)
    {
        if (!force && access != null && expires > DateTimeOffset.UtcNow) return access;
        if (refresh == null) throw new SyncFailure(Status.Auth);
        await Exchange(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct);
        return access!;
    }
    public async Task Logout(bool revoke, CancellationToken ct)
    {
        try
        {
            if (revoke && (refresh ?? access) is string token)
            {
                using var response = await http.PostAsync(Endpoint + "revoke", new FormUrlEncodedContent(new Dictionary<string, string> { { "token", token } }), ct);
                response.EnsureSuccessStatusCode();
            }
        }
        finally
        {
            access = refresh = null;
            if (Persistent && User != null) vault.Delete(User.SecretRef);
            User = null; Persistent = false;
        }
    }
}
