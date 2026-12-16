using CrossPlatformCloudSync.Core;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Unit")]
public sealed class CoreRulesTests
{
    static readonly Guid Folder = Guid.NewGuid();
    static readonly string Digest = new('b', 64);
    static Entry Doc(string path = "report.md", long size = 5) => new(path, size, Digest);
    static Snapshot Version(Entry[]? files = null, params Guid[] parents)
    {
        files ??= [Doc()];
        return new(1, Folder, "Documents", Guid.NewGuid(), parents, Guid.NewGuid(), "Office",
            DateTimeOffset.UnixEpoch, [], "archive-1", Digest, Format.Tree(files), files);
    }

    [Fact]
    public void InitialSyncAndConflictAreIndependentOfTimestamps()
    {
        Binding b = new("account", Folder, "Documents", "local");
        var a = Version();
        var other = Version([Doc(size: 12)], a.SnapshotId) with { CreatedUtc = DateTimeOffset.MinValue };
        var linked = b with { Base = a.SnapshotId, Tree = a.TreeSha256 };
        Assert.Empty(b.Patterns);
        Assert.Equal(Status.Waiting, Decision.Compare(b, [], [], null));
        Assert.Equal(Status.Upload, Decision.Compare(b, a.Files, [], null));
        Assert.Equal(Status.Download, Decision.Compare(b, [], [a], null));
        Assert.Equal(Status.Conflict, Decision.Compare(b, other.Files, [a], null));
        Assert.Equal(Status.Paused, Decision.Compare(linked with { Paused = true }, [], [], null));
        Assert.Equal(Status.Incomplete, Decision.Compare(linked, a.Files, [], a));
        Assert.Equal(Status.Incomplete, Decision.Compare(linked, a.Files, [other], null));
        Assert.Equal(Status.Incomplete, Decision.Compare(linked, a.Files, [other], other));
        Assert.Equal(Status.Incomplete, Decision.Compare(linked, a.Files, [other], Version()));
        Assert.Equal(Status.Incomplete, Decision.Compare(linked with { Tree = "unexpected" }, a.Files, [other], a));
        Assert.Equal(Status.Conflict, Decision.Compare(b, a.Files, [other], a));
        Assert.Equal(Status.Synced, Decision.Compare(linked, a.Files, [a], a));
        Assert.Equal(Status.Empty, Decision.Compare(linked, [], [a], a));
        Assert.Equal(Status.Upload, Decision.Compare(linked, other.Files, [a], a));
        Assert.Equal(Status.ConfirmReplace, Decision.Compare(linked, a.Files, [other], a));
        Assert.Equal(Status.Download, Decision.Compare(linked with { Automatic = true }, a.Files, [other], a));
        Assert.Equal(Status.Download, Decision.Compare(linked with { Process = "editor" }, a.Files, [other], a));
        Assert.Equal(Status.Conflict, Decision.Compare(linked, [Doc(size: 20)], [other], a));
        Assert.Equal(Status.Conflict, Decision.Compare(linked, a.Files, [a, other], a));
        Assert.Equal(Status.ConfirmMasks, Decision.Compare(linked with { Rules = ["*.tmp"] }, a.Files, [a], a));
        var renamed = Version([Doc("copy.md")], a.SnapshotId);
        Assert.Equal(Status.ConfirmRemoval, Decision.Compare(linked, renamed.Files, [a], a));
        Assert.Equal(Status.ConfirmRemoval, Decision.Compare(linked with { Automatic = true }, a.Files, [renamed], a));
    }

    [Fact]
    public void DeltaDistinguishesAdditionChangeAndRemoval()
    {
        var changes = Delta.Between([Doc(), Doc("before"), Doc("same")], [Doc("new"), Doc(size: 90), Doc("same")]);
        Assert.Equal(["new"], changes.Added);
        Assert.Equal(["report.md"], changes.Modified);
        Assert.Equal(["before"], changes.Removed);
    }

    [Fact]
    public void ManifestRejectsEachBrokenInvariant()
    {
        var v = Version();
        var parent = Guid.NewGuid();
        v.Validate();
        Snapshot[] invalid =
        [
            v with { SchemaVersion = 2 }, v with { FolderId = default }, v with { SnapshotId = default },
            v with { DeviceId = default }, v with { Parents = null! }, v with { Parents = [Guid.Empty] },
            v with { Parents = [parent, parent] }, v with { FolderName = " " }, v with { DeviceName = "a/b" },
            v with { ArchiveFileId = "a?b" }, v with { ArchiveSha256 = "bad" }, v with { Files = null! },
            v with { Files = [] }, v with { ExcludePatterns = null! }, v with { ExcludePatterns = ["x","x"] },
            v with { TreeSha256 = "wrong" }, v with { ExcludePatterns = ["*.md"] }
        ];
        Assert.All(invalid, item => Assert.Throws<InvalidDataException>(item.Validate));
    }

    [Fact]
    public void IdentifiersAndLabelsRespectInclusiveBoundaries()
    {
        using var stream = new MemoryStream("abc"u8.ToArray());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Format.Digest(stream));
        Assert.True(Format.Id("abc_Z-9"));
        Assert.True(Format.Id(new string('x', 256)));
        foreach (var id in new[] { null, "", "/", ".", " ", new string('x', 257) }) Assert.False(Format.Id(id));
        Assert.True(Format.Label(new string('x', 120)));
        foreach (var label in new[] { null, "", " ", "x\ny", "x:y", new string('x', 121) }) Assert.False(Format.Label(label));
        Assert.False(Format.Hash(null));
        Assert.False(Format.Hash(new string('x', 64)));
        Assert.False(Format.Hash(new string('0', 63)));
        Assert.True(Format.Hash(new string('A', 64)));
    }

    [Fact]
    public void RejectsNonPortablePathsAndEnforcesDepth()
    {
        Format.Check(new string('x', 255));
        Format.Check(string.Join("/", Enumerable.Repeat("x", 128)));
        string[] invalid = ["", null!, "a//b", "f.", "a ", "/x", "con.txt", "e\u0301", "a:b", "a\tb", "a\\b",
            new string('f', 2049), new string('x', 256), string.Join("/", Enumerable.Repeat("x", 129))];
        Assert.All(invalid, path => Assert.Throws<InvalidDataException>(() => Format.Check(path)));
    }

    [Fact]
    public void TreeRejectsAmbiguityAndOversizedInputs()
    {
        var boundary = Doc(size: Format.MaxBytes);
        Assert.True(Format.Hash(Format.Tree([boundary])));
        Assert.Equal(Format.Tree([Doc("a/b"), Doc("a/c")]), Format.Tree([Doc("a/c"), Doc("a/b")]));
        Entry[][] invalid =
        [
            [boundary, Doc("overflow", 1)], [Doc(size: -1)], [Doc() with { Sha256 = "?" }],
            [Doc("A/b"), Doc("a")], [Doc("a"), Doc("a/b")], [Doc(), Doc()], [Doc("A/b"), Doc("a/c")],
            Enumerable.Range(0, Format.MaxCount + 1).Select(i => Doc($"d{i}")).ToArray()
        ];
        Assert.All(invalid, set => Assert.Throws<InvalidDataException>(() => Format.Tree(set)));
    }

    [Fact]
    public void GlobPatternsAreNormalizedAndCaseSensitive()
    {
        var masks = new Masks([" *.tmp ", "", "backup/**/a?.txt", "*.tmp", "drafts/**", "e\u0301"]);
        Assert.Equal(["*.tmp", "backup/**/a?.txt", "drafts/**", "é"], masks.Patterns);
        foreach (string yes in new[] { "file.tmp", "dir/file.tmp", "backup/ax.txt", "backup/1/2/ax.txt", "drafts/a/b" })
            Assert.True(masks.Match(yes));
        foreach (string no in new[] { "file.TMP", "backup/abc.txt", "test/backup/ax.txt", "drafts2/12" })
            Assert.False(masks.Match(no));
        foreach (var bad in new[] { new string('x', 201), @"a\b", "a:b", "a/./b", "a/../b", "a//b" })
            Assert.Throws<InvalidDataException>(() => new Masks([bad]));
        Assert.Throws<InvalidDataException>(() => new Masks(Enumerable.Range(0, 65).Select(i => $"file{i}")));
    }

    [Fact]
    public void RejectsCyclesBrokenParentsAndDuplicateIdentities()
    {
        var v = Version();
        Assert.Throws<InvalidDataException>(() => new Graph(Guid.NewGuid(), [v]));
        Assert.Throws<InvalidDataException>(() => new Graph(Folder, [v, v]));
        Assert.Throws<InvalidDataException>(() => new Graph(Folder, [v with { Parents = [Guid.NewGuid()] }]));
        Assert.Throws<InvalidDataException>(() => new Graph(Folder, [v with { Parents = [v.SnapshotId] }]));
    }

    [Fact]
    public void RetentionPreservesCommonHistoryThroughMergesAndGaps()
    {
        var root = Version();
        var a = Version(null, root.SnapshotId);
        var b = Version(null, root.SnapshotId);
        var merge = Version(null, a.SnapshotId, b.SnapshotId);
        var fork = Version(null, root.SnapshotId);
        var chain = new List<Snapshot> { merge };
        for (int i = 0; i < 8; i++) chain.Add(Version(null, chain[^1].SnapshotId));
        var g = new Graph(Folder, [root, a, b, fork, .. chain]);
        var keep = g.Keep(v => v != chain[7]);
        Assert.Contains(root.SnapshotId, keep);
        Assert.Contains(fork.SnapshotId, keep);
        Assert.Contains(chain[3].SnapshotId, keep);
        Assert.DoesNotContain(chain[2].SnapshotId, keep);
        Assert.DoesNotContain(merge.SnapshotId, keep);
        var merged = new Graph(Folder, [root, a, b, merge]);
        Assert.Equal(4, merged.Keep(_ => true).Count);
        var gaps = new Graph(Folder, [root, a, b, Version(null, b.SnapshotId), Version(null, a.SnapshotId)]);
        Assert.Equal(5, gaps.Keep(v => v != b).Count);
    }
}
