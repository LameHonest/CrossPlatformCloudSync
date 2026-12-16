using System.Text.Json;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Desktop;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    internal static string SyntheticConfig(string directory)
    {
        var path = Path.Join(directory, "synthetic.json");
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new
        {
            installed = new { client_id = "synthetic.apps.googleusercontent.com", client_secret = "not-real" }
        }));
        return path;
    }

    [Fact]
    public async Task RestoredAccountChecksCloudRetainsOfflineCatalogAndRevokes()
    {
        using var google = new TestDrive();
        using var http = new HttpClient(google, false);
        var origin = new SyncEngine(db, account, new GoogleDriveStore(http, (_, _) => Task.FromResult("test"), account));
        Write(right, "from other device");
        Assert.Equal(Status.Synced, await origin.Sync(folderId));
        var vault = new OAuthTests.MemoryVault();
        var vm = new MainViewModel(da, new DriveConnection(http, vault, SyntheticConfig(root)), _ => Assert.Fail("Unexpected startup registration"));
        da.Set(StateTable.Account, "", default, new Account(account, "reference"));
        await vm.Startup();
        Assert.Equal("Auth", (await vm.Read()).Error);
        Assert.Throws<SyncFailure>(() => vm.Service);
        Assert.Throws<SyncFailure>(() => vm.Account);
        vault.Write("reference", "synthetic");
        a.Unbind(folderId);
        try
        {
            await vm.Run(vm.Startup);
            var state = await vm.Read();
            Assert.Equal(account, state.User);
            Assert.True(state.Configured);
            Assert.Null(state.Error);
            Assert.Equal(Status.Unbound, Assert.Single(state.Folders).State);
            Assert.Equal(folderId, Assert.Single(state.Activity).FolderId);
            var bound = vm.Service.Bind(folderId, "Design", left);
            Assert.Equal(Status.Queued, Assert.Single(vm.Snapshot().Folders).State);
            Assert.Equal(Status.Auth, Assert.Throws<SyncFailure>(() => vm.Save(bound with { Account = "foreign" })).Status);
            vm.Save(bound with { Paused = true, Automatic = true, Process = "editor" });
            Assert.Equal(Status.Paused, Assert.Single(vm.Snapshot().Folders).State);
            Assert.Equal("editor", da.Binding(account, folderId).Process);
            vm.Configure(new Options(15, false, true), "Desk");
            Assert.Equal(15, (await vm.Read()).Options.Seconds);
            Assert.Equal("Desk", da.Device.Name);
            google.Offline = true;
            await vm.Run(() => vm.Check(folderId));
            state = await vm.Read();
            Assert.Equal("Offline", state.Error);
            Assert.Equal(folderId, Assert.Single(state.Activity).FolderId);
            Assert.NotNull(state.Cache);
            google.Offline = false;
            await vm.Run(() => vm.Check());
            Assert.Null((await vm.Read()).Error);
            var (review, _) = await vm.Run(() => vm.Compare(folderId));
            Assert.Equal(folderId, review.Binding.FolderId);
            vm.CancelBackground();
            await vm.Run(() => vm.Logout(true));
            Assert.Null(vault.Value);
            Assert.Equal(1, google.Revocations);
            Assert.Null(da.Get<Account>(StateTable.Account, ""));
            Assert.Null((await vm.Read()).User);
            Assert.Empty((await vm.Read()).Activity);
            await vm.Logout(false);
            await vm.Check();
            Assert.Equal(1, google.Revocations);
        }
        finally { vm.Stop(); }
    }

    [Fact]
    public async Task OptionsValidateBeforeWriteAndBackupGroupsIgnoreUnrelatedFolders()
    {
        using var http = new HttpClient(new TestDrive());
        var vm = new MainViewModel(da, new DriveConnection(http, new OAuthTests.MemoryVault(), Path.Join(root, "missing.json")), _ => Assert.Fail("Unexpected startup registration"));
        var original = da.Device;
        foreach (var invalid in new[] { 14, 3601 })
            Assert.Throws<InvalidDataException>(() => vm.Configure(new Options(invalid), "Office"));
        Assert.Throws<InvalidDataException>(() => vm.Configure(new Options(), " "));
        Assert.Equal(original, da.Device);
        Assert.Equal(new Options(), vm.Settings);
        da.Backup(folderId);
        da.Backup(folderId);
        Directory.CreateDirectory(Path.Join(da.Data, "backups", "other"));
        Directory.CreateDirectory(Path.Join(da.Data, "backups", Guid.NewGuid().ToString()));
        var group = Assert.Single((await vm.Read()).Backups);
        Assert.Equal(folderId, group.FolderId);
        Assert.Equal(2, group.Count);
        Assert.Equal(Path.Join(da.Data, "backups", folderId.ToString()), group.Path);
        Assert.False(vm.Snapshot().Configured);
        await Assert.ThrowsAsync<InvalidDataException>(() => vm.Login(default, _ => Assert.Fail("Invalid config opened the browser")));
    }

    [Fact]
    public void FailedStartupRegistrationLeavesBothPreferencesUntouched()
    {
        using var http = new HttpClient(new TestDrive());
        var connection = new DriveConnection(http, new OAuthTests.MemoryVault(), SyntheticConfig(root));
        var vm = new MainViewModel(da, connection, _ => throw new IOException("registration"));
        var device = da.Device;
        Assert.Throws<IOException>(() => vm.Configure(new Options(120, true, true), "Renamed"));
        Assert.Equal(device, da.Device);
        Assert.Equal(new Options(), vm.Settings);
    }

    [Fact]
    public async Task DesktopQueueSerializesJobsAndRecoversAfterException()
    {
        using var http = new HttpClient(new TestDrive());
        var vm = new MainViewModel(da, new DriveConnection(http, new OAuthTests.MemoryVault(), SyntheticConfig(root)), _ => Assert.Fail("Unexpected startup registration"));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = vm.Run(async () =>
        {
            entered.SetResult();
            await leave.Task.WaitAsync(TimeSpan.FromSeconds(10));
            throw new IOException();
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var queued = vm.Read();
        Assert.False(queued.IsCompleted);
        leave.SetResult();
        await Assert.ThrowsAsync<IOException>(() => first);
        Assert.True((await queued.WaitAsync(TimeSpan.FromSeconds(10))).Configured);
    }
}

[Trait("Category", "Unit")]
public class DesktopTextTests
{
    [Fact]
    public void SupportsSizeBoundariesAndFallbacks()
    {
        foreach (var (value, suffix) in new[] { (1023, " B"), (1024, " KiB"), (1048576, " MiB"), (1073741824, " GiB") })
            Assert.EndsWith(suffix, Resources.Size(value));
        Assert.Equal(Resources.T("NoDate"), Resources.Date(null));
        Assert.Equal("unknown", Resources.HelpFor("unknown"));
        Assert.False(Resources.Contains("unknown"));
        Assert.All(Enum.GetNames<Status>(), key => Assert.True(Resources.Contains(key), key));
    }
}
