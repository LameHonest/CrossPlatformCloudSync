using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Desktop;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Unit")]
public sealed class ErrorAndDisplayTests
{
    [Fact]
    public void ClassifiesErrorsWithoutExposingExceptionMessages()
    {
        (Exception error, Status status)[] cases =
        [
            (new SyncFailure(Status.Quota),Status.Quota), (new UnauthorizedAccessException(),Status.Denied),
            (new DirectoryNotFoundException(),Status.Missing),(new HttpRequestException(),Status.Offline),
            (new TaskCanceledException(),Status.Offline),(new IOException("changed"),Status.Busy),
            (new IOException("space"),Status.Space),(new InvalidDataException("limit"),Status.Limit),
            (new InvalidDataException("path"),Status.Unsafe),(new InvalidDataException("collision"),Status.Unsafe),
            (new InvalidDataException("folder"),Status.Unsafe),(new IOException("link"),Status.Unsafe),
            (new IOException("type"),Status.Unsafe),(new InvalidDataException("zip"),Status.Archive),
            (new IOException("other"),Status.Error),(new Exception("other"),Status.Error)
        ];
        foreach (var (error, status) in cases)
        {
            Assert.Equal(status, SyncAgent.Code(error));
            Assert.Equal(status, MainViewModel.Code(error));
            Assert.True(Resources.Contains(status.ToString()));
        }
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1024, "1 KiB")]
    [InlineData(1536, "1.5 KiB")]
    [InlineData(1048576, "1 MiB")]
    [InlineData(1073741824, "1 GiB")]
    [InlineData(2147483648, "2 GiB")]
    public void FileSizeUnitsAreConsistent(long bytes, string expected)
    {
        var prev = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(expected, Resources.Size(bytes));
        }
        finally { CultureInfo.CurrentCulture = prev; }
    }

    [Fact]
    public void DefaultsAllowTimeToFinishWritingFiles()
    {
        Assert.Equal(TimeSpan.FromSeconds(8), Timing.Default.Quiet);
        Assert.Equal(TimeSpan.FromSeconds(2), Timing.Default.Verify);
        Assert.Equal(TimeSpan.FromSeconds(1), Timing.Default.Tick);
        Assert.False(new Options().Startup);
        Assert.False(new Options().Hide);
        Assert.Equal(60, new Options().Seconds);
    }

    [Fact]
    public void CatalogRejectsWrongArchiveTypeIdentityLengthOrDigest()
    {
        var file = new Entry("log.txt", 0, new string('a', 64));
        var snap = new Snapshot(1, Guid.NewGuid(), "Notes", Guid.NewGuid(), [], Guid.NewGuid(), "PC", DateTimeOffset.UtcNow,
            [], "key", new string('b', 64), Format.Tree([file]), [file]);
        var info = new ObjectInfo("key", snap.FolderId, snap.SnapshotId, false, 1, snap.ArchiveSha256);
        bool CanRead(ObjectInfo x) => new Catalog([], new() { ["key"] = x }).Available(snap);
        Assert.True(CanRead(info));
        Assert.True(CanRead(info with { Digest = null }));
        Assert.False(CanRead(info with { Manifest = true }));
        Assert.False(CanRead(info with { FolderId = Guid.NewGuid() }));
        Assert.False(CanRead(info with { Snapshot = Guid.NewGuid() }));
        Assert.False(CanRead(info with { Size = 0 }));
        Assert.False(CanRead(info with { Size = Format.MaxZip + 1 }));
        Assert.False(CanRead(info with { Digest = "wrong" }));
    }
}

public sealed partial class Exchange
{
    [Fact]
    public async Task ProcessPauseAndResumeDoNotLoseChanges()
    {
        var item = da.Binding(account, folderId);
        using var current = Process.GetCurrentProcess();
        Assert.False(Processes.Active(item));
        Assert.True(Processes.Active(item with { Process = current.ProcessName }));
        Assert.False(Processes.Active(item with { Process = Guid.NewGuid().ToString("N") }));
        using var agent = new SyncAgent(da, account, a, timing: Fast);
        bool active = true;
        agent.Active = _ => active;
        Write(left, "hold");
        await agent.Cycle();
        Assert.Equal(Status.Busy, agent.States[folderId]);
        active = false;
        await agent.Cycle();
        Assert.Equal(Status.Busy, agent.States[folderId]);
        Assert.Empty(await store.List(default));
        await agent.Cycle();
        Assert.Equal(Status.Synced, agent.States[folderId]);
        da.Save(da.Binding(account, folderId) with { Paused = true });
        agent.Changed(folderId);
        await agent.Cycle();
        Assert.Equal(Status.Paused, agent.States[folderId]);
        Assert.Empty(da.All<string>(StateTable.Queue));
        agent.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.Cycle());
    }

    class Unreliable(string folder) : FolderStore(folder)
    {
        public bool Offline = true;
        public override Task<ObjectInfo[]> List(CancellationToken ct) => Offline ? throw new HttpRequestException() : base.List(ct);
    }

    [Fact]
    public async Task FailedCatalogLeavesDurableQueueAndCanRecover()
    {
        var unstable = new Unreliable(cloud);
        using var agent = new SyncAgent(da, account, new SyncEngine(da, account, unstable), timing: Fast);
        List<Guid> logs = [];
        agent.Log = (_, id) => logs.Add(id);
        Write(left, "unsent");
        await agent.Cycle();
        Assert.Equal(Status.Offline, agent.Failure);
        Assert.Equal(Status.Offline, agent.States[folderId]);
        Assert.Equal(Guid.Empty, Assert.Single(logs));
        Assert.Single(da.All<string>(StateTable.Queue));
        unstable.Offline = false;
        agent.Wake();
        await agent.Cycle();
        Assert.Null(agent.Failure);
        Assert.Equal(Status.Synced, agent.States[folderId]);
        Assert.Empty(da.All<string>(StateTable.Queue));
    }

    [Fact]
    public async Task BadInputIsLoggedOnlyForItsFolder()
    {
        var bad = da.Binding(account, folderId) with { Rules = ["../bad"] };
        da.Save(bad);
        using var agent = new SyncAgent(da, account, a, timing: Fast);
        var errors = new List<(Guid id, Status status)>();
        agent.Log = (ex, id) => errors.Add((id, SyncAgent.Code(ex)));
        await agent.Cycle();
        Assert.Equal((folderId, Status.Archive), Assert.Single(errors));
        Assert.Equal(Status.Archive, agent.States[folderId]);
        Assert.Empty(await store.List(default));
    }

    [Fact]
    public void DiagnosticsNeverLogRawExceptionsAndTolerateLocks()
    {
        using var http = new HttpClient();
        var vm = new MainViewModel(da, new DriveConnection(http, new CredentialVault(da.Data), Path.Join(root, "missing.json")), _ => Assert.Fail("Unexpected startup registration"));
        vm.Record(new IOException("sample private path"));
        var path = Path.Join(da.Data, "diagnostics.log");
        Assert.DoesNotContain("sample private path", File.ReadAllText(path));
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
        da.Log(folderId, "while-locked");
    }

    [Fact]
    public void VaultRefusesNonIdentifiersAndMissingKeys()
    {
        var vault = new CredentialVault(da.Data);
        Assert.Throws<InvalidDataException>(() => vault.Read("../key"));
        Assert.Throws<InvalidDataException>(() => vault.Write("", "test"));
        Assert.Throws<InvalidDataException>(() => vault.Delete("a/b"));
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(vault.Read("absent"));
        vault.Delete("absent");
        File.WriteAllBytes(Path.Join(da.Data, "corrupt.dpapi"), [1, 2, 3]);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => vault.Read("corrupt"));
        vault.Delete("corrupt");
        Assert.Null(vault.Read("corrupt"));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("no-directory")]
    [InlineData("disk")]
    [InlineData("comment")]
    [InlineData("size")]
    [InlineData("encrypted")]
    [InlineData("count")]
    [InlineData("name-length")]
    [InlineData("signature")]
    public async Task ArchiveStructureMustMatchBeforeAnyWrite(string change)
    {
        await Pair();
        var version = (await a.CatalogAsync()).Items.Single().Version;
        var path = Path.Join(root, "archive.zip");
        var bytes = File.ReadAllBytes(Path.Join(cloud, version.ArchiveFileId));
        int end = bytes.Length - 22;
        int start = BitConverter.ToInt32(bytes, end + 16);
        switch (change)
        {
            case "empty": bytes = []; break;
            case "no-directory": bytes[end] = 0; break;
            case "comment": bytes[end + 20] = 1; break;
            case "disk": bytes[end + 4] = 1; break;
            case "size": bytes[end + 12]++; break;
            case "count": bytes[end + 10]++; break;
            case "encrypted": bytes[start + 8] |= 1; break;
            case "name-length": bytes[start + 28]++; break;
            case "signature": bytes[start] = 0; break;
        }
        File.WriteAllBytes(path, bytes);
        var target = Path.Join(root, "unpack");
        Assert.Throws<InvalidDataException>(() => FileTree.Extract(version with { ArchiveSha256 = FileTree.HashFile(path) }, path, target));
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal("common", Read(right));
    }
}
