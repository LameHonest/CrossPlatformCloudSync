using System.Text.Json;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    [Fact]
    public void NativeSqliteIncludesTheAggregateLimitFix()
    {
        using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        db.Open();
        Assert.True(Version.Parse(db.ServerVersion) >= new Version(3, 50, 2), db.ServerVersion);
    }

    [Theory]
    [InlineData("GameSync")]
    [InlineData("CloudSync")]
    [InlineData("CrossPlatformCloudSync")]
    public void AnUpgradeKeepsTheDatabaseAndTheCredentialNamespace(string installedName)
    {
        var profile = new ProfileDatabase(Path.Join(root, installedName));
        var identity = profile.Device;
        profile.Set(StateTable.Account, "", default, new Account("sample", "private-key-reference"));
        var selected = ProfileDatabase.ProfileDirectory(root);
        Assert.Equal(profile.Data, selected);
        Assert.Equal(installedName, ProductInfo.ServiceName(selected));
        var after = new ProfileDatabase(selected);
        Assert.Equal(identity, after.Device);
        Assert.Equal("private-key-reference", after.Get<Account>(StateTable.Account, "")!.SecretRef);
    }

    [Fact]
    public void OlderInstallationsKeepThePreviousLookupOrder()
    {
        var original = new ProfileDatabase(Path.Join(root, "GameSync"));
        var recent = new ProfileDatabase(Path.Join(root, "CloudSync"));
        Assert.Equal(original.Data, ProfileDatabase.ProfileDirectory(root));
        Assert.NotEqual(original.Device.Id, recent.Device.Id);
    }

    [Fact]
    public async Task PublishedVersionsAndLocalReferencesKeepTheirV1FieldNames()
    {
        Write(left, "notes", "draft.md");
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        var known = Assert.Single((await a.CatalogAsync()).Items);
        var raw = await store.Manifest(known.Info.Id, default);
        using var document = JsonDocument.Parse(raw);
        Assert.Equal(folderId, document.RootElement.GetProperty("gameId").GetGuid());
        Assert.Equal("Documents", document.RootElement.GetProperty("gameName").GetString());
        Assert.False(document.RootElement.TryGetProperty("folderId", out _));
        Assert.Equal(raw, JsonSerializer.SerializeToUtf8Bytes(known.Version, Format.Json));
        var reference = JsonSerializer.SerializeToElement(known.Info, Format.Json);
        Assert.Equal(folderId, reference.GetProperty("game").GetGuid());
        var binding = JsonSerializer.SerializeToElement(da.Binding(account, folderId), Format.Json);
        Assert.Equal(folderId, binding.GetProperty("game").GetGuid());
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal("notes", Read(right, "draft.md"));
    }

    [Fact]
    public async Task FolderStoreReadsV1PascalCaseObjectReferences()
    {
        var version = Guid.NewGuid();
        var legacy = new { Id = "item", Game = folderId, Snapshot = version, Manifest = false, Size = 1L };
        File.WriteAllText(Path.Join(cloud, "item.meta"), JsonSerializer.Serialize(legacy));
        File.WriteAllBytes(Path.Join(cloud, "item"), [42]);
        var listed = Assert.Single(await store.List(default));
        Assert.Equal(folderId, listed.FolderId);
        Assert.Equal(version, listed.Snapshot);
        Assert.Equal(listed, await store.Find("item", default));
    }

    [Fact]
    public void LegacyBindingDeserializesWithoutResettingItsBaseOrExclusions()
    {
        var version = Guid.NewGuid();
        var old = JsonSerializer.SerializeToUtf8Bytes(new
        {
            account,
            game = folderId,
            name = "Documents",
            root = left,
            @base = version,
            tree = new string('1', 64),
            rules = new[] { "*.tmp" },
            paused = true,
            process = "editor",
            automatic = false
        });
        var binding = JsonSerializer.Deserialize<Binding>(old, Format.Json)!;
        Assert.Equal(folderId, binding.FolderId);
        Assert.Equal(version, binding.Base);
        Assert.Equal("*.tmp", Assert.Single(binding.Patterns));
        Assert.True(binding.Paused);
        Assert.Equal("editor", binding.Process);
    }
}
