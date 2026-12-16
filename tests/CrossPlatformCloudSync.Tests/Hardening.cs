using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    [Fact]
    public async Task T11_MaskChangeAndOldArchive()
    {
        Write(left, "first", "settings.ini");
        await Pair();
        var old = da.Binding(account, folderId).Base;
        var review = a.Inspect(folderId, await a.CatalogAsync());
        string[] rules = ["*.ini"];
        Assert.Equal(Status.Synced, await a.ChangeMasks(review, rules, FileTree.Scan(left, rules), false));
        Assert.Equal(Status.ConfirmMasks, await b.Sync(folderId));
        Write(right, "other", "settings.ini");
        var remote = b.Inspect(folderId, await b.CatalogAsync());
        await b.ChangeMasks(remote, rules, FileTree.Scan(right, rules), true);
        await b.Sync(folderId);
        Assert.Equal("other", Read(right, "settings.ini"));
        Write(left, "second", "settings.ini");
        Write(left, "new");
        await a.Sync(folderId);
        await a.Choose(a.Inspect(folderId, await a.CatalogAsync()), old, true);
        Assert.Equal("second", Read(left, "settings.ini"));
        Assert.Equal("common", Read(left));
        await b.Sync(folderId);
        Assert.Equal("other", Read(right, "settings.ini"));
    }
    [Fact]
    public async Task T15_PublishDuringBackup()
    {
        await Pair();
        Write(left, "v2"); await a.Sync(folderId);
        b.Checkpoint = phase =>
        {
            if (phase == "backup")
            {
                Write(left, "v3");
                Task.Run(() => a.Sync(folderId)).GetAwaiter().GetResult();
            }
        };
        await Assert.ThrowsAsync<SyncFailure>(() => b.Sync(folderId));
        Assert.Equal("common", Read(right));
    }
    [Fact]
    public async Task T09_KeepStaging()
    {
        await Pair(); Write(left, "next"); await a.Sync(folderId);
        b.Checkpoint = phase => { if (phase == "intent") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        db.PruneStaging();
        var j = Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
        Assert.True(Directory.Exists(j.Prepared));
        new SyncEngine(db, account, store).Recover();
        db.PruneStaging();
        Assert.False(Directory.Exists(j.Prepared));
        Assert.Equal("common", Read(j.Backup));
        Assert.Equal("next", Read(right));
    }
    [Fact]
    public async Task ConfirmByDefault()
    {
        b.Bind(folderId, "test", right);
        await Pair();
        Write(left, "changed"); await a.Sync(folderId);
        Assert.Equal(Status.ConfirmReplace, await b.Sync(folderId));
        Assert.Equal("common", Read(right));
    }
    [Fact]
    public async Task T09_MissingPreparedRollsBack()
    {
        await Pair();
        Write(left, "next");
        Write(left, "other", "02.sav");
        await a.Sync(folderId);
        b.Checkpoint = phase => { if (phase == "changed") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        var j = Assert.Single(db.All<Journal>(StateTable.ApplyJournal));
        Directory.Move(j.Prepared, j.Prepared + "-missing");
        new SyncEngine(db, account, store).Recover();
        Assert.Empty(db.All<Journal>(StateTable.ApplyJournal));
        Assert.Equal("common", Read(right));
        Assert.False(File.Exists(Path.Join(right, "02.sav")));
        Assert.Equal(j.Before.Base, db.Binding(account, folderId).Base);
    }
    [Fact]
    public void T10_DirectoryLinks()
    {
        var link = Path.Combine(left, "link");
        try { Directory.CreateSymbolicLink(link, right); }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return; }
        catch (IOException) when (OperatingSystem.IsWindows()) { return; }
        Assert.Throws<IOException>(() => FileTree.Scan(left, []));
        Assert.Throws<IOException>(() => FileTree.FileAt(left, "link/data"));
        Directory.Delete(link);
    }
    [WindowsDesktopFact]
    public void T12_Vault()
    {
        var vault = new CredentialVault(da.Data);
        const string secret = "synthetic-credential";
        try { vault.Write("temp", secret); }
        catch (System.Security.Cryptography.CryptographicException e) when (e.Message == "DPAPI 2" && Environment.GetEnvironmentVariable("CI") != "true")
        {
            // A sandbox without a loaded profile cannot protect data. Fail closed and check the filesystem.
            Assert.Null(vault.Read("temp"));
            Assert.Empty(Directory.EnumerateFiles(da.Data, "temp*"));
            return;
        }
        Assert.Equal(secret, vault.Read("temp"));
        Assert.DoesNotContain(secret, File.ReadAllText(Path.Join(da.Data, "temp.dpapi")));
        vault.Delete("temp"); Assert.Null(vault.Read("temp"));
    }
}
