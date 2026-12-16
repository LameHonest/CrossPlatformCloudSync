using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;

namespace CrossPlatformCloudSync.Desktop;

public sealed class MainViewModel(ProfileDatabase db, DriveConnection connection, Action<bool> configureStartup)
{
    readonly WorkspaceReader workspace = new(db);
    readonly SemaphoreSlim serial = new(1);
    OAuth? auth;
    SyncEngine? engine;
    SyncAgent? agent;
    string? failure;

    public SyncEngine Service => engine ?? throw new SyncFailure(Status.Auth);
    public string Account => auth?.User?.PermissionId ?? throw new SyncFailure(Status.Auth);
    public event Action? Updated;
    public void Stop() { agent?.Dispose(); agent = null; }
    public void CancelBackground() => agent?.Cancel();

    public Options Settings => workspace.Settings;
    public string Data => db.Data;

    public Screen Snapshot() => workspace.Read(auth?.User?.PermissionId, agent?.States,
        agent?.Failure?.ToString() ?? failure, auth is { Persistent: false }, connection.Configured, Record);

    public Task<T> Run<T>(Func<Task<T>> job) => Task.Run(async () =>
    {
        await serial.WaitAsync();
        try { return await job(); }
        finally { serial.Release(); }
    });
    public Task Run(Func<Task> job) => Run(async () => { await job(); return true; });
    public Task<Screen> Read() => Run(() => Task.FromResult(Snapshot()));
    public void Configure(Options settings, string device)
    {
        if (!Format.Label(device) || !Options.IsValidInterval(settings.Seconds)) throw new InvalidDataException("name");
        if (settings.Startup != Settings.Startup) configureStartup(settings.Startup);
        if (agent != null) agent.Seconds = settings.Seconds;
        db.Batch([
            (StateTable.Device, "", default, db.Device with { Name = device }, ""),
            (StateTable.Preference, "", default, settings, "options")
        ]);
    }
    public async Task Startup()
    {
        var user = db.Get<Account>(StateTable.Account, "");
        if (user == null || !connection.Configured) return;
        var client = connection.CreateClient();
        try { client.Load(user); }
        catch { failure = "Auth"; return; }
        Enter(client);
        await Check();
    }
    public async Task<OAuth> Login(CancellationToken ct, Action<string>? launch = null)
    {
        var client = connection.CreateClient();
        await client.Login(ct, launch);
        return client;
    }
    public void Enter(OAuth client)
    {
        auth = client;
        db.Set(StateTable.Account, "", default, client.Persistent ? client.User : null);
        engine = new(db, Account, connection.OpenStore(client, Account));
        failure = null;
        agent = new SyncAgent(db, Account, Service) { Seconds = Settings.Seconds, Log = Record, Updated = () => Updated?.Invoke() };
        agent.Start(job => Run(job));
    }
    public async Task Logout(bool revoke)
    {
        var client = auth;
        Stop(); auth = null; engine = null; failure = null;
        db.Set(StateTable.Account, "", default, null);
        if (client != null) await client.Logout(revoke, default);
    }
    public void Save(Binding b)
    {
        if (b.Account != Account) throw new SyncFailure(Status.Auth);
        var current = db.Binding(Account, b.FolderId);
        db.Save(current with { Paused = b.Paused, Automatic = b.Automatic, Process = b.Process });
    }
    public static Status Code(Exception e) => SyncAgent.Code(e);
    public void Record(Exception e, Guid id = default) => db.Log(id, $"{Code(e)} {e.GetType().Name}");
    public Task Check(Guid? only = null) => agent?.Cycle(only) ?? Task.CompletedTask;
    public async Task<(Review Review, Catalog Catalog)> Compare(Guid folderId)
    {
        var catalog = await Service.CatalogAsync();
        return (Service.Inspect(folderId, catalog), catalog);
    }
}
