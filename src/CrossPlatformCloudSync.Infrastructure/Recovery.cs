using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public sealed partial class SyncEngine
{
    public Func<Binding, Entry[], CancellationToken, Task> Stable { get; set; } = (_, _, _) => Task.CompletedTask;
    public Action<string> Checkpoint { get; set; } = _ => { };
    public Func<Binding, bool> Blocked { get; set; } = _ => false;
    void Guard(Binding b)
    {
        if (b.Paused || Blocked(b)) throw new SyncFailure(Status.Busy);
        FileTree.SafeRoot(b.Root);
    }
    void Verify(Binding b, Entry[] expected)
    {
        Guard(b);
        if (Format.Tree(FileTree.Scan(b.Root, b.Patterns)) != Format.Tree(expected)) throw new SyncFailure(Status.Busy);
    }
    static string? Current(string root, string name)
    {
        string path = FileTree.FileAt(root, name);
        return FileTree.Attributes(path) == null ? null : FileTree.HashFile(path);
    }
    void Finish(Binding b, Snapshot target)
    {
        db.Batch([(StateTable.Binding,account,b.FolderId,Applied(b,target),""),
            (StateTable.ApplyJournal,account,b.FolderId,null,""),(StateTable.PendingOperation,account,b.FolderId,null,"")]);
    }
    void SaveStep(Journal j, string phase)
    {
        db.Set(StateTable.ApplyJournal, account, j.Before.FolderId, j);
        db.Log(j.OperationId, phase);
        Checkpoint(phase);
    }
    async Task Apply(Binding b, Entry[] local, Snapshot s, string prepared, CancellationToken ct, string? backup = null)
    {
        Verify(b, local);
        if (!s.ExcludePatterns.SequenceEqual(b.Patterns)) throw new SyncFailure(Status.ConfirmMasks);
        if (Format.Tree(FileTree.Scan(prepared, [])) != s.TreeSha256) throw new InvalidDataException("prepared");
        // A case-only rename or a file/directory transition cannot be safely applied by replacement.
        Format.Tree(local.Concat(s.Files).DistinctBy(f => f.Path).Select(f => f with { Size = 0 }));
        var changes = Delta.Between(local, s.Files);
        FileTree.Space(b.Root, s.Files.Sum(f => f.Size));
        FileTree.Space(db.Data, local.Sum(f => f.Size));
        foreach (var f in s.Files) FileTree.FileAt(b.Root, f.Path);
        if (backup == null)
        {
            backup = db.Backup(b.FolderId);
            FileTree.Copy(b.Root, backup, local);
        }
        if (Format.Tree(FileTree.Scan(backup, [])) != Format.Tree(local)) throw new IOException("backup");
        Checkpoint("backup");
        var latest = (await CatalogAsync(ct)).Graph(b.FolderId);
        if (latest.Heads.Length != 1 || latest.Tips.Single() != s.SnapshotId) throw new SyncFailure(Status.Conflict);
        Verify(b, local);
        var j = new Journal(Guid.NewGuid(), b, local, s, backup, prepared, changes, 0);
        SaveStep(j, "journal");
        Continue(j);
    }
    // Forward recovery is safe only when every file is an old or a target value.
    void Continue(Journal j)
    {
        var b = j.Before;
        Guard(b);
        var old = j.Old.ToDictionary(f => f.Path);
        var next = j.Target.Files.ToDictionary(f => f.Path);
        var actual = FileTree.Scan(b.Root, b.Patterns).ToDictionary(f => f.Path);
        if (j.Temp != null && actual.TryGetValue(j.Temp, out var partial))
        {
            var file = FileTree.FileAt(b.Root, j.Temp);
            var expected = (j.Reversing ? old : next).Values;
            if (!expected.Any(f => f.Sha256 == partial.Sha256))
            {
                // Interrupted writes may leave a prefix. Keep the bytes outside the tree before removing our temp.
                var preserved = db.Backup(b.FolderId);
                FileTree.Copy(b.Root, preserved, [partial]);
                if (Current(b.Root, j.Temp) != partial.Sha256) throw new SyncFailure(Status.Recovery);
            }
            File.Delete(file);
            actual.Remove(j.Temp);
        }
        foreach (var key in old.Keys.Union(next.Keys).Union(actual.Keys))
        {
            var current = actual.GetValueOrDefault(key);
            if (current != old.GetValueOrDefault(key) && current != next.GetValueOrDefault(key))
                throw new SyncFailure(Status.Recovery);
        }
        if (Format.Tree(FileTree.Scan(j.Backup, [])) != Format.Tree(j.Old)) throw new SyncFailure(Status.Recovery);
        if (!j.Reversing && (!Directory.Exists(j.Prepared) || Format.Tree(FileTree.Scan(j.Prepared, [])) != j.Target.TreeSha256))
        {
            j = j with { Reversing = true, Temp = null, Step = 0 };
            SaveStep(j, "rollback");
        }
        if (j.Reversing) (old, next) = (next, old);
        int index = 0;
        foreach (var name in j.Changes.Added.Concat(j.Changes.Modified).Concat(j.Changes.Removed))
        {
            index++;
            Guard(b);
            var before = old.GetValueOrDefault(name)?.Sha256;
            var after = next.GetValueOrDefault(name)?.Sha256;
            var current = Current(b.Root, name);
            if (current == after) continue;
            if (current != before) throw new SyncFailure(Status.Recovery);
            var path = FileTree.FileAt(b.Root, name, true);
            if (after == null)
            {
                Guard(b);
                if (Current(b.Root, name) != before) throw new SyncFailure(Status.Recovery);
                File.Delete(path);
            }
            else
            {
                string temp = name[..(name.LastIndexOf('/') + 1)] + ".cloudsync-" + Guid.NewGuid().ToString("N");
                var tempPath = FileTree.FileAt(b.Root, temp);
                j = j with { Temp = temp };
                SaveStep(j, "intent");
                using (var src = File.OpenRead(FileTree.FileAt(j.Reversing ? j.Backup : j.Prepared, name)))
                using (var dst = new FileStream(tempPath, FileMode.CreateNew))
                { FileTree.Transfer(src, dst, next[name].Size); dst.Flush(true); }
                Checkpoint("staged");
                if (Current(b.Root, temp) != after || Current(b.Root, name) != before) throw new SyncFailure(Status.Recovery);
                Guard(b);
                if (before != null)
                {
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tempPath, File.GetUnixFileMode(path) &
                        (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite));
                    File.Replace(tempPath, path, null);
                }
                else File.Move(tempPath, path);
            }
            Checkpoint("changed");
            j = j with { Step = index, Temp = null };
            SaveStep(j, "step");
        }
        Verify(b, j.Reversing ? j.Old : j.Target.Files);
        Checkpoint("verified");
        if (j.Reversing)
            db.Batch([(StateTable.Binding,account,b.FolderId,b,""),(StateTable.ApplyJournal,account,b.FolderId,null,""),
                (StateTable.PendingOperation,account,b.FolderId,null,"")]);
        else Finish(b, j.Target);
        Checkpoint("committed");
    }
    public void Recover()
    {
        foreach (var j in db.All<Journal>(StateTable.ApplyJournal, account))
        {
            try
            {
                var current = db.Binding(account, j.Before.FolderId);
                if (current.Root == j.Before.Root && !current.Paused) Continue(j with { Before = current });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SyncFailure or InvalidDataException)
            { /* Retain the journal and block this folder until the user resolves it. */ }
        }
    }
    public string PreserveInterrupted(Guid folderId)
    {
        var j = db.Get<Journal>(StateTable.ApplyJournal, account, folderId) ?? throw new InvalidOperationException();
        var files = FileTree.Scan(j.Before.Root, j.Before.Patterns);
        var path = db.Backup(folderId);
        FileTree.Copy(j.Before.Root, path, files);
        Verify(j.Before, files);
        db.Batch([(StateTable.ApplyJournal,account,folderId,null,""),(StateTable.PendingOperation,account,folderId,null,""),
            (StateTable.Binding,account,folderId,j.Before with {Base=null,Tree=null,Paused=true},"")]);
        return path;
    }
}
