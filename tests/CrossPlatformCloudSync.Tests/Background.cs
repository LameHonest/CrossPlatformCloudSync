using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

public sealed partial class Exchange
{
    static Timing Fast => new(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMilliseconds(30));
    [Fact]
    public async Task T13_Automatic()
    {
        using var pc = new SyncAgent(da, account, a, timing: Fast) { Seconds = 1 };
        using var deck = new SyncAgent(db, account, b, timing: Fast) { Seconds = 1 };
        await pc.Cycle(); await deck.Cycle();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        deck.Updated = () => { if (deck.States[folderId] == Status.Synced) received.TrySetResult(); };
        pc.Start(f => f()); deck.Start(f => f());
        Write(left, "auto");
        await received.Task.WaitAsync(TimeSpan.FromSeconds(9));
        Assert.Equal("auto", Read(right));
        Assert.Equal(2, (await store.List(default)).Length);
    }
    [Fact]
    public async Task T13_MissedWakeManual()
    {
        await Pair();
        Write(left, "update"); await a.Sync(folderId);
        using var agent = new SyncAgent(db, account, b, timing: new(TimeSpan.Zero, TimeSpan.FromMilliseconds(40), TimeSpan.FromSeconds(1)));
        int writes = 0;
        b.Checkpoint = stage => { if (stage == "changed") writes++; };
        agent.Wake();
        await Task.WhenAll(agent.Cycle(), agent.Cycle(folderId), agent.Cycle());
        await agent.Cycle();
        Assert.Equal(1, writes);
        Assert.Equal(2, (await store.List(default)).Count(o => o.Manifest));
        Assert.Equal("update", Read(right));
    }
    [Fact]
    public async Task T08_ProcessOnApply()
    {
        await Pair();
        Write(left, "latest"); await a.Sync(folderId);
        using var agent = new SyncAgent(db, account, b, timing: Fast);
        bool active = false;
        agent.Active = _ => active;
        b.Checkpoint = s => { if (s == "backup") active = true; };
        await agent.Cycle();
        Assert.Equal(Status.Busy, agent.States[folderId]);
        Assert.Equal("common", Read(right));
        b.Checkpoint = _ => { };
        active = false;
        await agent.Cycle();
        Assert.Equal("latest", Read(right));
    }
    [Fact]
    public async Task T17_UnbindAndExit()
    {
        await Pair();
        var agent = new SyncAgent(da, account, a, timing: Fast);
        await agent.Cycle();
        a.Unbind(folderId);
        Write(left, "private");
        await agent.Cycle();
        agent.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.Cycle());
        Assert.Equal("private", Read(left)); Assert.Equal("common", Read(right));
        Assert.Single((await b.CatalogAsync()).Items);
        Assert.Empty(da.Bindings());
    }
    [Fact]
    public async Task T12_AccountIsolation()
    {
        await Pair();
        var other = new SyncEngine(da, "other", store);
        Assert.Throws<InvalidDataException>(() => other.Bind(Guid.NewGuid(), "other", left));
        Assert.Empty(da.Bindings("other"));
        Assert.Empty(da.All<Known>(StateTable.KnownSnapshot, "other"));
        Assert.Single(da.Bindings(account));
    }
    [Fact]
    public async Task T08_Stabilization()
    {
        using var agent = new SyncAgent(da, account, a, timing: new Timing(TimeSpan.FromSeconds(8), TimeSpan.Zero, TimeSpan.Zero));
        Write(left, "early");
        agent.Changed(folderId);
        await agent.Cycle();
        Assert.Equal(Status.Busy, agent.States[folderId]);
        Assert.Empty((await store.List(default)));
        Assert.Single(da.All<string>(StateTable.Queue, account));
    }
}
