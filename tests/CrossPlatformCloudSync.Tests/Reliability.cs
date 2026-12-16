using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using System.IO.Compression;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    async Task Pair()
    {
        Write(left, "common");
        await a.Sync(folderId); await b.Sync(folderId);
    }
    [Fact]
    public async Task T03_Later()
    {
        Write(left, "left"); Write(right, "right");
        await a.Sync(folderId);
        Assert.Equal(Status.Conflict, await b.Sync(folderId));
        db.Save(db.Binding(account, folderId) with { Paused = true });
        Assert.Equal(Status.Paused, await b.Sync(folderId));
        Assert.Equal("right", Read(right)); Assert.Equal("left", Read(left));
    }
    class Skew : TimeProvider { public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch; }
    [Fact]
    public async Task T04_Offline()
    {
        await Pair();
        Write(left, "pc"); Write(right, "deck");
        await new SyncEngine(db, account, store, new Skew()).Sync(folderId);
        Assert.Equal(Status.Conflict, await a.Sync(folderId));
        var r = a.Inspect(folderId, await a.CatalogAsync());
        await a.Choose(r, r.Graph.Tips.Single());
        Assert.Equal("deck", Read(left));
        Assert.Contains(Directory.GetFiles(Path.Join(da.Data, "backups"), "01.sav", SearchOption.AllDirectories),
            p => File.ReadAllText(p) == "pc");
    }
    class Delay(string dir, Guid hidden) : FolderStore(dir)
    {
        public override async Task<ObjectInfo[]> List(CancellationToken ct) =>
            (await base.List(ct)).Where(x => x.Snapshot != hidden).ToArray();
    }
    async Task Fork()
    {
        await Pair();
        Write(left, "A"); Write(right, "B");
        await a.Sync(folderId);
        var isolated = new SyncEngine(db, account, new Delay(cloud, da.Binding(account, folderId).Base!.Value));
        await isolated.Sync(folderId);
        Assert.Equal(Status.Conflict, await a.Sync(folderId));
    }
    [Fact]
    public async Task T05_Fork()
    {
        await Fork();
        var r = a.Inspect(folderId, await a.CatalogAsync());
        Assert.Equal(2, r.Graph.Heads.Length);
        await a.Choose(r, null);
        Assert.Equal(r.Graph.Tips, (await a.CatalogAsync()).Graph(folderId).Heads.Single().Parents);
        await b.Sync(folderId);
        Assert.Equal("A", Read(right));
    }
    [Theory]
    [InlineData("uploaded", 0)]
    [InlineData("published", 1)]
    public async Task T06_Ambiguous(string stage, int visible)
    {
        Write(left, "new");
        a.Checkpoint = x => { if (x == stage) throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        Assert.Equal(visible, (await b.CatalogAsync()).Items.Length);
        await new SyncEngine(da, account, store).Sync(folderId);
        Assert.Equal(2, (await store.List(default)).Length);
    }
    [Fact]
    public async Task T07_Removal()
    {
        Write(left, "extra", "second"); await Pair();
        Directory.Move(left, left + "-detached");
        Assert.Equal(Status.Missing, await a.Sync(folderId));
        Directory.Move(left + "-detached", left);
        File.Delete(Path.Join(left, "second"));
        Assert.Equal(Status.ConfirmRemoval, await a.Sync(folderId));
        await a.Choose(a.Inspect(folderId, await a.CatalogAsync()), null);
        Assert.Equal(Status.ConfirmRemoval, await b.Sync(folderId));
        Assert.Equal("extra", Read(right, "second"));
        var r = b.Inspect(folderId, await b.CatalogAsync());
        await b.Choose(r, r.Graph.Tips.Single());
        Assert.False(File.Exists(Path.Join(right, "second")));
        File.Delete(Path.Join(left, "01.sav"));
        Assert.Equal(Status.Empty, await a.Sync(folderId));
        Assert.Equal("common", Read(right));
    }
    [Fact]
    public async Task T08_Busy()
    {
        Write(left, "v1");
        a.Blocked = _ => true;
        await Assert.ThrowsAsync<SyncFailure>(() => a.Sync(folderId));
        a.Blocked = _ => false;
        a.Checkpoint = s => { if (s == "uploaded") Write(left, "v2"); };
        await Assert.ThrowsAsync<SyncFailure>(() => a.Sync(folderId));
        Assert.Empty((await b.CatalogAsync()).Items);
        if (OperatingSystem.IsWindows())
        {
            using var held = File.Open(Path.Join(left, "01.sav"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            await Assert.ThrowsAsync<IOException>(() => a.Sync(folderId));
        }
    }
    [Theory]
    [InlineData("backup")]
    [InlineData("journal")]
    [InlineData("intent")]
    [InlineData("staged")]
    [InlineData("changed")]
    [InlineData("step")]
    [InlineData("verified")]
    [InlineData("committed")]
    public async Task T09_Crash(string stage)
    {
        await Pair();
        Write(left, "new"); Write(left, "extra", "02.sav"); await a.Sync(folderId);
        b.Checkpoint = x => { if (x == stage) throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        var restart = new SyncEngine(new ProfileDatabase(db.Data), account, store);
        restart.Recover();
        Assert.Empty(db.All<Journal>(StateTable.ApplyJournal));
        if (stage == "backup") Assert.Equal("common", Read(right));
        else { Assert.Equal("new", Read(right)); Assert.Equal("extra", Read(right, "02.sav")); }
    }
    [Fact]
    public async Task T09_External()
    {
        await Pair(); Write(left, "new"); await a.Sync(folderId);
        b.Checkpoint = x => { if (x == "changed") throw new IOException(); };
        await Assert.ThrowsAsync<IOException>(() => b.Sync(folderId));
        Write(right, "third");
        b.Recover();
        Assert.Equal(Status.Recovery, await b.Sync(folderId));
        Assert.Equal("third", Read(right));
    }
    [Theory]
    [InlineData("../outside")]
    [InlineData("c:/test")]
    [InlineData(@"a\b")]
    [InlineData("a/CON.txt")]
    [InlineData("a//file")]
    [InlineData("e\u0301")]
    [InlineData("x./z")]
    public void T10_Names(string path) => Assert.Throws<InvalidDataException>(() => Format.Check(path));
    [Fact]
    public void T10_Limits()
    {
        Entry x = new("A.sav", 0, new string('a', 64));
        foreach (string p in new[] { "a.sav", "A.sav", "A.sav/a" })
            Assert.Throws<InvalidDataException>(() => Format.Tree([x, x with { Path = p }]));
        Assert.Throws<InvalidDataException>(() => Format.Tree([x with { Size = Format.MaxBytes + 1 }]));
    }
    [Theory]
    [InlineData("link")]
    [InlineData("corrupt")]
    [InlineData("escape")]
    [InlineData("duplicate")]
    public async Task T10_Malicious(string kind)
    {
        await Pair();
        var s = (await a.CatalogAsync()).Graph(folderId).Heads.Single();
        var zip = Path.Join(root, "bad.zip");
        Write(root, "untouched", "outside");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var e = z.CreateEntry(kind == "escape" ? "../outside" : "01.sav");
            if (kind == "link") e.ExternalAttributes = unchecked((int)0xa0000000);
            using (var writer = new StreamWriter(e.Open())) writer.Write("common");
            if (kind == "duplicate") z.CreateEntry("01.sav");
        }
        if (kind != "corrupt") s = s with { ArchiveSha256 = FileTree.HashFile(zip) };
        Assert.Throws<InvalidDataException>(() => FileTree.Extract(s, zip, Path.Join(root, "target")));
        Assert.Equal("untouched", Read(root, "outside"));
    }
    [Fact]
    public async Task T11_Masks_Restore()
    {
        string[] patterns = ["*.ini", "temp/**/slot*"];
        Assert.True(new Masks(patterns).Match("d/x.ini"));
        Assert.False(new Masks(patterns).Match("d/x.INI"));
        Assert.True(new Masks(patterns).Match("temp/x/y/slot1"));
        Assert.True(new Masks(patterns).Match("temp/slot2"));
        a.Bind(folderId, "test", left, true, patterns);
        b.Bind(folderId, "test", right, true, patterns);
        Write(right, "settings", "settings.ini"); await Pair();
        var old = da.Binding(account, folderId).Base;
        Write(left, "v2"); await a.Sync(folderId); await b.Sync(folderId);
        Write(right, "local", "settings.ini");
        await a.Choose(a.Inspect(folderId, await a.CatalogAsync()), old, true);
        await b.Sync(folderId);
        Assert.Equal("local", Read(right, "settings.ini"));
        Assert.Equal("common", Read(right));
        Assert.Equal(3, (await a.CatalogAsync()).Items.Length);
    }
    [Fact]
    public async Task T14_Missing()
    {
        await Pair();
        var item = (await a.CatalogAsync()).Items.Single();
        Assert.Throws<InvalidDataException>(() => new Graph(folderId, [item.Version with { Parents = [Guid.NewGuid()] }]));
        Assert.Throws<InvalidDataException>(() => new Graph(folderId, [item.Version with { Parents = [item.Version.SnapshotId] }]));
        File.Move(Path.Join(cloud, item.Info.Id), Path.Join(cloud, "missing"));
        await Assert.ThrowsAsync<SyncFailure>(() => b.Sync(folderId));
        Assert.Single(db.All<Known>(StateTable.KnownSnapshot));
    }
    [Fact]
    public async Task T15_Stale()
    {
        await Pair(); Write(left, "another"); Write(right, "local"); await a.Sync(folderId);
        var r = b.Inspect(folderId, await b.CatalogAsync());
        Write(right, "third");
        await Assert.ThrowsAsync<SyncFailure>(() => b.Choose(r, r.Graph.Tips.Single()));
        Assert.Equal("third", Read(right));
    }
    [Fact]
    public async Task T16_History()
    {
        await Pair();
        for (int i = 0; i < 7; i++) { Write(left, "v" + i); await a.Sync(folderId); }
        var c = await a.CatalogAsync();
        Assert.Equal(3, c.Cleanup(folderId).Length);
        await a.Clean(folderId, c.Cleanup(folderId));
        Assert.Equal(Status.Synced, await b.Sync(folderId));
        Assert.Equal("v6", Read(right));
        Assert.Equal(8, (await b.CatalogAsync()).Items.Length);
    }
    [Fact]
    public async Task T16_Conflict()
    {
        await Fork();
        var c = await a.CatalogAsync();
        Assert.Empty(c.Cleanup(folderId));
        Assert.Equal(2, c.Graph(folderId).Tips.Length);
    }
}
