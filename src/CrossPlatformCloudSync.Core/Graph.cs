namespace CrossPlatformCloudSync.Core;

public sealed class Graph
{
    public Dictionary<Guid, Snapshot> Nodes { get; }
    public Snapshot[] Heads { get; }
    public Guid[] Tips => Heads.Select(s => s.SnapshotId).ToArray();
    public Graph(Guid folderId, IEnumerable<Snapshot> versions)
    {
        Nodes = [];
        foreach (var s in versions)
        {
            s.Validate();
            if (s.FolderId != folderId || !Nodes.TryAdd(s.SnapshotId, s)) throw new InvalidDataException("duplicate");
        }
        var children = Nodes.Keys.ToDictionary(k => k, _ => 0);
        foreach (var parent in Nodes.Values.SelectMany(s => s.Parents))
        {
            if (!Nodes.ContainsKey(parent)) throw new InvalidDataException("parent");
            children[parent]++;
        }
        Heads = Nodes.Values.Where(s => children[s.SnapshotId] == 0).OrderBy(s => s.SnapshotId).ToArray();
        var q = new Queue<Snapshot>(Heads);
        int visited = 0;
        while (q.TryDequeue(out var s))
        {
            visited++;
            foreach (var parent in s.Parents) if (--children[parent] == 0) q.Enqueue(Nodes[parent]);
        }
        if (visited != Nodes.Count) throw new InvalidDataException("cycle");
    }
    public HashSet<Guid> Keep(Func<Snapshot, bool> available)
    {
        // Walk every parent edge. A missing archive does not count towards five.
        Dictionary<Guid, int> depth = [];
        var pending = new Queue<(Guid id, int n)>(Tips.Select(i => (i, 0)));
        while (pending.TryDequeue(out var x))
        {
            if (x.n >= 5 || depth.TryGetValue(x.id, out var old) && old <= x.n) continue;
            depth[x.id] = x.n;
            var s = Nodes[x.id];
            foreach (var p in s.Parents) pending.Enqueue((p, x.n + (available(s) ? 1 : 0)));
        }
        var keep = depth.Keys.ToHashSet();
        if (Heads.Length > 1)
        {
            // Preserve every shared ancestor, including bases shared by a subset of tips.
            HashSet<Guid> prior = [];
            foreach (var tip in Tips)
            {
                HashSet<Guid> seen = [];
                var stack = new Stack<Guid>([tip]);
                while (stack.TryPop(out var id))
                {
                    if (!seen.Add(id)) continue;
                    if (prior.Contains(id)) keep.Add(id);
                    foreach (var p in Nodes[id].Parents) stack.Push(p);
                }
                prior.UnionWith(seen);
            }
        }
        return keep;
    }
}
