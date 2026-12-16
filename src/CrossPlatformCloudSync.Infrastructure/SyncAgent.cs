using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.NetworkInformation;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public sealed record Timing(TimeSpan Quiet, TimeSpan Verify, TimeSpan Tick)
{
    public static Timing Default => new(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
}
public static class Processes
{
    public static bool Active(Binding b)
    {
        if (string.IsNullOrEmpty(b.Process)) return false;
        try
        {
            foreach (var p in Process.GetProcessesByName(b.Process))
            {
                using (p) if (!p.HasExited) return true;
            }
            // Wine and some Unix process APIs include the extension or truncate to 15 characters.
            if (!OperatingSystem.IsWindows())
            {
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        string name;
                        try { name = p.ProcessName; } catch (InvalidOperationException) { continue; }
                        if (name.Equals(b.Process + ".exe", StringComparison.OrdinalIgnoreCase) ||
                            name.Length >= 15 && b.Process.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            return false;
        }
        catch { return true; }
    }
}

public sealed class SyncAgent : IDisposable
{
    readonly ProfileDatabase db;
    readonly string account;
    readonly SyncEngine service;
    readonly TimeProvider clock;
    readonly Timing timing;
    readonly ConcurrentDictionary<Guid, DateTimeOffset> dirty = [];
    readonly Dictionary<Guid, FileSystemWatcher> watchers = [];
    readonly Dictionary<Guid, Status> statuses = [];
    readonly HashSet<Guid> running = [];
    readonly CancellationTokenSource stop = new();
    readonly object gate = new();
    Task? current;
    Task? loop;
    volatile bool refresh = true;
    DateTimeOffset next, last;
    int errors;
    public Status? Failure { get; private set; }
    public IReadOnlyDictionary<Guid, Status> States => statuses;
    public int Seconds { get; set; } = 60;
    public Action<Exception, Guid>? Log { get; set; }
    public Action? Updated { get; set; }
    public Func<Binding, bool> Active { get; set; } = Processes.Active;
    public SyncAgent(ProfileDatabase db, string account, SyncEngine service, TimeProvider? clock = null, Timing? timing = null)
    {
        this.db = db; this.account = account; this.service = service;
        this.clock = clock ?? TimeProvider.System;
        this.timing = timing ?? Timing.Default;
        service.Blocked = b => Active(b);
        service.Stable = Stable;
        last = this.clock.GetUtcNow();
        service.Recover();
    }
    public static Status Code(Exception e) => e switch
    {
        SyncFailure f => f.Status,
        UnauthorizedAccessException => Status.Denied,
        DirectoryNotFoundException => Status.Missing,
        HttpRequestException or TaskCanceledException => Status.Offline,
        IOException { Message: "changed" } => Status.Busy,
        IOException { Message: "space" } => Status.Space,
        InvalidDataException { Message: "limit" } => Status.Limit,
        InvalidDataException { Message: "path" or "collision" or "folder" } or IOException { Message: "link" or "type" } => Status.Unsafe,
        InvalidDataException => Status.Archive,
        _ => Status.Error
    };
    public void Changed(Guid folderId) => dirty[folderId] = clock.GetUtcNow();
    public void Wake() => refresh = true;
    void Network(object? sender, NetworkAvailabilityEventArgs e) { if (e.IsAvailable) Wake(); }
    void Watch(Binding[] bindings)
    {
        foreach (var (id, w) in watchers.ToArray())
            if (!bindings.Any(b => b.FolderId == id && !b.Paused && b.Root == w.Path && Directory.Exists(b.Root)))
            { w.Dispose(); watchers.Remove(id); }
        foreach (var b in bindings.Where(x => !x.Paused && !watchers.ContainsKey(x.FolderId) && Directory.Exists(x.Root)))
        {
            try
            {
                FileTree.SafeRoot(b.Root);
                var w = new FileSystemWatcher(b.Root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName |
                    NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
                };
                FileSystemEventHandler change = (_, _) => Changed(b.FolderId);
                w.Changed += change; w.Created += change; w.Deleted += change; w.Renamed += (_, _) => Changed(b.FolderId);
                w.Error += (_, _) => { Changed(b.FolderId); Wake(); };
                w.EnableRaisingEvents = true;
                watchers.Add(b.FolderId, w);
            }
            catch (Exception e) { Log?.Invoke(e, b.FolderId); }
        }
    }
    async Task Stable(Binding b, Entry[] local, CancellationToken ct)
    {
        if (dirty.TryGetValue(b.FolderId, out var stamp) && clock.GetUtcNow() - stamp < timing.Quiet)
            throw new SyncFailure(Status.Busy);
        await Task.Delay(timing.Verify, clock, ct);
        if (Active(b) || dirty.TryGetValue(b.FolderId, out var changed) && changed != stamp ||
            Format.Tree(local) != Format.Tree(FileTree.Scan(b.Root, b.Patterns))) throw new SyncFailure(Status.Busy);
    }
    public void Start(Func<Func<Task>, Task> dispatch)
    {
        NetworkChange.NetworkAvailabilityChanged += Network;
        loop = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(timing.Tick, clock, stop.Token);
                    var now = clock.GetUtcNow();
                    if (now - last > timing.Tick * 5 || now < last) Wake();
                    last = now;
                    if (refresh || now >= next || dirty.Any(x => now - x.Value >= timing.Quiet) && errors == 0)
                        await dispatch(async () =>
                        {
                            if (stop.IsCancellationRequested) return;
                            await Cycle();
                            last = clock.GetUtcNow();
                            Updated?.Invoke();
                        });
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception e) { Log?.Invoke(e, default); }
            }
        });
    }
    public Task Cycle(Guid? only = null)
    {
        lock (gate)
        {
            if (current is { IsCompleted: false }) return current;
            return current = Run(only, stop.Token);
        }
    }
    async Task Run(Guid? only, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        refresh = false;
        db.PruneStaging();
        var all = db.Bindings(account);
        Watch(all);
        var bindings = all.Where(b => only == null || only == b.FolderId).ToArray();
        foreach (var k in dirty.Keys.Where(k => !all.Any(b => b.FolderId == k && !b.Paused))) dirty.TryRemove(k, out _);
        foreach (var b in bindings.Where(x => !x.Paused))
            db.Set(StateTable.Queue, account, b.FolderId, clock.GetUtcNow().ToString("O"));
        Catalog catalog;
        try
        {
            catalog = await service.CatalogAsync(ct);
            Failure = null; errors = 0;
        }
        catch (Exception e)
        {
            Log?.Invoke(e, default);
            Failure = Code(e);
            foreach (var b in bindings) statuses[b.FolderId] = Failure.Value;
            errors = Math.Min(5, errors + 1);
            next = clock.GetUtcNow().AddSeconds(Math.Min(900, Seconds * (1 << errors)));
            return;
        }
        foreach (var binding in bindings)
        {
            ct.ThrowIfCancellationRequested();
            await SyncFolderAsync(binding, catalog, ct);
        }
        db.PruneStaging();
        next = clock.GetUtcNow().AddSeconds(Math.Min(300, Seconds + Random.Shared.NextDouble() * 3));
    }

    async Task SyncFolderAsync(Binding binding, Catalog catalog, CancellationToken ct)
    {
        var id = binding.FolderId;
        var signal = dirty.GetValueOrDefault(id);
        try
        {
            if (ShouldWait(binding, signal))
            {
                statuses[id] = Status.Busy;
                return;
            }

            if (db.Get<Journal>(StateTable.ApplyJournal, account, id) != null) service.Recover();
            var status = await service.Sync(id, ct, catalog);
            statuses[id] = status;

            // Preserve a newer watcher signal that arrived during the transfer.
            dirty.TryRemove(new KeyValuePair<Guid, DateTimeOffset>(id, signal));
            if (status is Status.Queued or Status.Busy) Changed(id);
            if (status is Status.Synced or Status.Waiting or Status.Paused)
                db.Set(StateTable.Queue, account, id, null);
        }
        catch (Exception error)
        {
            Log?.Invoke(error, id);
            statuses[id] = Code(error);
            if (statuses[id] == Status.Busy) Changed(id);
            else dirty.TryRemove(new KeyValuePair<Guid, DateTimeOffset>(id, signal));
        }
    }

    bool ShouldWait(Binding binding, DateTimeOffset lastChange)
    {
        var id = binding.FolderId;
        bool busy = !binding.Paused && Active(binding);
        if (busy) running.Add(id);
        bool closed = !busy && running.Remove(id);
        if (binding.Paused) return false;
        if (!busy && !closed) return clock.GetUtcNow() - lastChange < timing.Quiet;
        Changed(id);
        return true;
    }

    public void Cancel() => stop.Cancel();
    public void Dispose()
    {
        NetworkChange.NetworkAvailabilityChanged -= Network;
        stop.Cancel();
        foreach (var w in watchers.Values) w.Dispose();
        watchers.Clear();
    }
}
