using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Integration")]
public sealed partial class Exchange : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("gs-").FullName;
    readonly Guid folderId = Guid.NewGuid();
    const string account = "test";
    readonly ProfileDatabase da, db;
    readonly SyncEngine a, b;
    readonly string left, right, cloud;
    readonly FolderStore store;
    public Exchange()
    {
        string Dir(string name) => Directory.CreateDirectory(Path.Join(root, name)).FullName;
        left = Dir("pc"); right = Dir("deck"); cloud = Dir("drive");
        da = new(Dir("dataA")); db = new(Dir("dataB")); store = new(cloud);
        a = new(da, account, store); b = new(db, account, store);
        a.Bind(folderId, "Documents", left, true);
        b.Bind(folderId, "Documents", right, true);
    }
    static void Write(string dir, string value, string name = "01.sav") => File.WriteAllText(FileTree.FileAt(dir, name, true), value);
    static string Read(string dir, string name = "01.sav") => File.ReadAllText(FileTree.FileAt(dir, name));
    public void Dispose() => Directory.Delete(root, true);
    [Fact]
    public void ReusesExistingProfileWithoutCopying()
    {
        Assert.Equal(Path.Join(root, "CrossPlatformCloudSync"), ProfileDatabase.ProfileDirectory(root));
        var old = new ProfileDatabase(Path.Join(root, "GameSync"));
        var identity = old.Device;
        var oldName = "GameSync " + identity.Id.ToString("N")[..6];
        old.Set(StateTable.Device, "", default, identity with { Name = oldName });
        old.Set(StateTable.Account, "", default, new Account("example", "local-reference"));
        var reopened = new ProfileDatabase(ProfileDatabase.ProfileDirectory(root));
        Assert.Equal(old.Data, reopened.Data);
        Assert.Equal(identity.Id, reopened.Device.Id);
        Assert.Equal(Device.DefaultName(identity.Id), reopened.Device.Name);
        Assert.Equal(oldName, reopened.Get<Device>(StateTable.Device, "")!.Name);
        Assert.Equal("local-reference", reopened.Get<Account>(StateTable.Account, "")!.SecretRef);
        Assert.False(Directory.Exists(Path.Join(root, "CrossPlatformCloudSync")));
        old.Set(StateTable.Device, "", default, identity with { Name = "Office laptop" });
        Assert.Equal("Office laptop", reopened.Device.Name);
    }

    [Fact]
    public async Task T01_Exchange()
    {
        Assert.NotEqual(da.Device.Id, db.Device.Id);
        Write(left, "А", "Путь с пробелом/01.sav");
        Write(left, "", "empty");
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal("", Read(right, "empty"));
        Assert.Equal("А", Read(right, "Путь с пробелом/01.sav"));
        Write(right, "B", "Путь с пробелом/01.sav");
        await b.Sync(folderId); await a.Sync(folderId);
        Assert.Equal("B", Read(left, "Путь с пробелом/01.sav"));
        await a.Sync(folderId); await b.Sync(folderId);
        Assert.Equal(2, (await store.List(default)).Count(o => o.Manifest));
    }
    [Fact]
    public async Task T02_Metadata()
    {
        Write(left, "abc"); Write(left, "abcd", "b");
        await a.Sync(folderId);
        File.SetLastWriteTimeUtc(Path.Join(left, "b"), DateTime.UtcNow.AddDays(-1));
        var entries = FileTree.Scan(left, []);
        Assert.Equal(Format.Tree(entries), Format.Tree(entries.Reverse()));
        await a.Sync(folderId);
        Assert.Equal(2, (await store.List(default)).Length);
    }
}
