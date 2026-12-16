using System.Net.Sockets;
using System.Xml.Linq;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Desktop;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Unit")]
public sealed class LaunchTests
{
    [Fact]
    public void StartupUsesTheAppHostWhenInvokedThroughDotnet()
    {
        var prefix = Path.Join("Apps", "Cloud Sync");
        Assert.Equal(Path.Join(prefix, "CrossPlatformCloudSync.exe"), Integration.AppHost("dotnet.exe", prefix, true));
        Assert.Equal(Path.Join(prefix, "CrossPlatformCloudSync"), Integration.AppHost("/usr/bin/dotnet", prefix, false));
        Assert.Equal("custom.exe", Integration.AppHost("custom.exe", prefix, true));
    }
}

sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "Requires a Unix file system.";
    }
}

public sealed partial class Exchange
{
    [Theory]
    [InlineData(true, "GameSync")]
    [InlineData(true, "CloudSync")]
    [InlineData(true, "CrossPlatformCloudSync")]
    [InlineData(false, "GameSync")]
    [InlineData(false, "CloudSync")]
    [InlineData(false, "CrossPlatformCloudSync")]
    public void StartupRegistrationRoundTripsInAnIsolatedHome(bool mac, string profile)
    {
        var label = profile.ToLowerInvariant();
        var exe = "/home/user/Apps $ \"100%\" & Data/CrossPlatformCloudSync";
        var file = mac ? Path.Join(root, "Library", "LaunchAgents", $"org.{label}.desktop.plist")
            : Path.Join(root, "autostart", $"{label}.desktop");
        Integration.RegisterUnix(false, mac, root, exe, profile);
        Integration.RegisterUnix(true, mac, root, exe, profile);
        Assert.True(File.Exists(file));
        if (mac)
        {
            var doc = XDocument.Load(file);
            Assert.Equal(exe, doc.Descendants("array").Single().Element("string")!.Value);
            Assert.Equal($"org.{label}.desktop", doc.Descendants("string").First().Value);
        }
        else
        {
            var command = Assert.Single(File.ReadAllLines(file), line => line.StartsWith("Exec="));
            Assert.Equal("Exec=\"/home/user/Apps \\$ \\\"100%%\\\" & Data/CrossPlatformCloudSync\"", command);
        }
        Assert.Throws<InvalidDataException>(() => Integration.RegisterUnix(true, mac, root, "one\ntwo", profile));
        Assert.True(File.Exists(file));
        Integration.RegisterUnix(false, mac, root, exe, profile);
        Assert.False(File.Exists(file));
    }

    [UnixFact]
    public async Task UnixReplacementPreservesReadWritePermissionsAndClearsExecutableBits()
    {
        if (OperatingSystem.IsWindows()) return;
        await Pair();
        var path = FileTree.FileAt(right, "01.sav");
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute);
        Write(left, "new bytes");
        Assert.Equal(Status.Synced, await a.Sync(folderId));
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal(mode, File.GetUnixFileMode(path));
        Assert.Equal("new bytes", Read(right));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(db.Data));
    }

    [UnixFact]
    public void UnixDomainSocketIsRejectedBeforeReading()
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        string path = Path.Join(left, "ipc");
        socket.Bind(new UnixDomainSocketEndPoint(path));
        Assert.Throws<IOException>(() => FileTree.Scan(left, []));
    }

    [Fact]
    public async Task SchedulerLogsFailedDispatchAndRunsTheNextTick()
    {
        using var agent = new SyncAgent(da, account, a, timing: Fast);
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        agent.Log = (e, _) => error.TrySetResult(e);
        agent.Updated = () => finished.TrySetResult();
        agent.Start(work => ++attempts == 1 ? throw new IOException() : work());
        Assert.IsType<IOException>(await error.Task.WaitAsync(TimeSpan.FromSeconds(8)));
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(Status.Waiting, agent.States[folderId]);
        Assert.True(attempts >= 2);
    }

    [Fact]
    public async Task ChangedFilesAreBlockedByBothStabilityChecks()
    {
        Write(left, "first");
        var binding = da.Binding(account, folderId);
        var before = FileTree.Scan(left, []);
        using var agent = new SyncAgent(da, account, a, timing: new(TimeSpan.FromMinutes(1), TimeSpan.Zero, TimeSpan.FromSeconds(1)));
        Write(left, "second");
        Assert.Equal(Status.Busy, (await Assert.ThrowsAsync<SyncFailure>(() => a.Stable(binding, before, default))).Status);
        agent.Changed(folderId);
        Assert.Equal(Status.Busy, (await Assert.ThrowsAsync<SyncFailure>(() => a.Stable(binding, FileTree.Scan(left, []), default))).Status);
        Assert.Empty(await store.List(default));
    }

    [Fact]
    public async Task RestoringAnOlderVersionWithNoIncludedFilesCannotPublishEmptyData()
    {
        Write(left, "original", "one.txt");
        await a.Sync(folderId);
        var initial = a.Inspect(folderId, await a.CatalogAsync());
        Write(left, "second", "two.dat");
        var current = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Synced, await a.ChangeMasks(current, ["*.txt"], FileTree.Scan(left, ["*.txt"]), false));
        var review = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(Status.Empty, await a.Choose(review, initial.Graph.Tips.Single(), true));
        Assert.Equal("second", Read(left, "two.dat"));
        Assert.Equal("original", Read(left, "one.txt"));
        Assert.Equal(2, (await a.CatalogAsync()).Items.Length);
    }
}
