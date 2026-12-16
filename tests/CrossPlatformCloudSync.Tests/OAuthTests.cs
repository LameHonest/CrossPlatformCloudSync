using System.Net;
using System.Net.Http.Json;
using System.Web;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Integration")]
public class OAuthTests
{
    [Fact]
    public void RequiresDesktopClientAndRedactsConfiguration()
    {
        var path = Path.GetTempFileName();
        try
        {
            foreach (var malformed in new[] {
                "{", "null", """{"web":{}}""", """{"installed":{}}""",
                """{"installed":{"client_id":"test.apps.googleusercontent.com","client_secret":""}}""",
                """{"installed":{},"installed":{}}""" })
            {
                File.WriteAllText(path, malformed);
                Assert.False(ClientConfig.IsConfigured(path));
                Assert.Equal("oauth", Assert.Throws<InvalidDataException>(() => ClientConfig.Load(path)).Message);
            }
            File.WriteAllText(path, """{"installed":{"client_id":"test.apps.googleusercontent.com","client_secret":"dummy"}}""");
            Assert.True(ClientConfig.IsConfigured(path));
            Assert.Equal("Google Desktop OAuth [redacted]", ClientConfig.Load(path).ToString());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CallbackRequiresMatchingStateAndSingleCode()
    {
        Assert.Throws<InvalidDataException>(() => OAuth.ParseCallback("/?state=bad&code=x", "test"));
        Assert.Throws<InvalidDataException>(() => OAuth.ParseCallback("/?state=test&code=", "test"));
        Assert.Throws<InvalidDataException>(() => OAuth.ParseCallback("/?state=test&code=x&code=y", "test"));
        Assert.Throws<OperationCanceledException>(() => OAuth.ParseCallback("/?error=access_denied&state=test", "test"));
    }

    internal sealed class MemoryVault : ICredentialVault
    {
        public string? Value { get; private set; }
        public string? Read(string id) => Value;
        public void Write(string id, string token) => Value = token;
        public void Delete(string id) => Value = null;
    }

    sealed class GoogleHandler : HttpMessageHandler
    {
        public string? Challenge, Redirect;
        public int Requests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("https://oauth2.googleapis.com/token", request.RequestUri!.AbsoluteUri);
                var fields = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
                Assert.Equal("synthetic-id", fields["client_id"]);
                Assert.Equal("synthetic-secret", fields["client_secret"]);
                Assert.Equal("authorization_code", fields["grant_type"]);
                Assert.Equal("test-code", fields["code"]);
                Assert.Equal(Redirect, fields["redirect_uri"]);
                Assert.Equal(Challenge, OAuth.Challenge(fields["code_verifier"]!));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        access_token = "access",
                        refresh_token = "refresh",
                        expires_in = 3600
                    })
                };
            }
            Assert.Equal("https://www.googleapis.com/drive/v3/about?fields=user(permissionId)", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer access", request.Headers.Authorization!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { user = new { permissionId = "user1" } }) };
        }
    }

    [Fact]
    public async Task DesktopFlowSendsOnlyDriveFileAndExchangesMatchingVerifier()
    {
        using var handler = new GoogleHandler();
        using var http = new HttpClient(handler);
        using var callback = new HttpClient(new HttpClientHandler { UseProxy = false });
        var vault = new MemoryVault();
        var oauth = new OAuth(http, new("synthetic-id", "synthetic-secret"), vault);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<string>? response = null;
        await oauth.Login(stop.Token, url =>
        {
            var endpoint = new Uri(url);
            Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", endpoint.GetLeftPart(UriPartial.Path));
            var fields = HttpUtility.ParseQueryString(endpoint.Query);
            Assert.Equal("https://www.googleapis.com/auth/drive.file", fields["scope"]);
            Assert.Equal("offline", fields["access_type"]);
            Assert.Equal("code", fields["response_type"]);
            Assert.Equal("S256", fields["code_challenge_method"]);
            Assert.Null(fields["client_secret"]);
            Assert.Null(fields["code_verifier"]);
            Assert.True(fields["state"]?.Length >= 32);
            handler.Challenge = fields["code_challenge"];
            handler.Redirect = fields["redirect_uri"];
            Assert.Equal("127.0.0.1", new Uri(handler.Redirect!).Host);
            response = callback.GetStringAsync(handler.Redirect + "?state=" + fields["state"] + "&code=test-code", stop.Token);
        });
        Assert.Equal("Return to Cross Platform Cloud Sync.", await response!);
        Assert.Equal(2, handler.Requests);
        Assert.True(oauth.Persistent);
        Assert.Equal("user1", oauth.User!.PermissionId);
        Assert.Equal("refresh", vault.Value);
        await oauth.Logout(false, stop.Token);
        Assert.Null(vault.Value);
    }

    [Fact]
    public async Task CancelStopsListenerBeforeExchange()
    {
        using var handler = new GoogleHandler();
        using var http = new HttpClient(handler);
        using var stop = new CancellationTokenSource();
        var oauth = new OAuth(http, new("synthetic-id", "synthetic-secret"), new MemoryVault());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => oauth.Login(stop.Token, _ => stop.Cancel()));
        Assert.Null(oauth.User);
        Assert.Equal(0, handler.Requests);
    }
}
