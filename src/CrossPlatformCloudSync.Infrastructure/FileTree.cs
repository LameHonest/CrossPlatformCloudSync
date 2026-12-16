using System.IO.Compression;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public static class FileTree
{
    public static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    public static bool Within(string child, string parent)
    {
        var p = Full(parent);
        var c = Full(child);
        return c.Equals(p, StringComparison.OrdinalIgnoreCase) ||
            c.StartsWith(Path.EndsInDirectorySeparator(p) ? p : p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
    public static bool Overlap(string a, string b) => Within(a, b) || Within(b, a);

    public static void SafeRoot(string root)
    {
        for (var d = new DirectoryInfo(root); d != null; d = d.Parent)
        {
            var attr = File.GetAttributes(d.FullName);
            if (!attr.HasFlag(FileAttributes.Directory) || attr.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("link");
        }
    }
    public static void ValidateFolder(string root, string data, IEnumerable<string> other)
    {
        root = FileSafety.Canonical(root);
        SafeRoot(root);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] system = OperatingSystem.IsWindows() ? [Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)]
            : ["/bin", "/boot", "/dev", "/etc", "/proc", "/root", "/run/systemd", "/sbin", "/sys", "/usr", "/var/lib", "/System", "/Library", "/Applications"];
        if (Directory.GetParent(root) == null || Within(home, root) ||
            (OperatingSystem.IsWindows() ? new[] { "System Volume Information", "$Recycle.Bin", "Recovery" }.Any(p => Within(root, Path.Join(Path.GetPathRoot(root), p))) :
            new[] { "/tmp", "/var", "/home", "/opt", "/run", "/mnt", "/media", "/Users", "/Volumes" }.Contains(root)) || Overlap(root, data) || Overlap(root, AppContext.BaseDirectory)
            || system.Any(p => !string.IsNullOrEmpty(p) && Within(root, p)) || other.Any(p => Overlap(root, p)))
            throw new InvalidDataException("folder");
        if (OperatingSystem.IsWindows() && root.StartsWith(@"\\", StringComparison.Ordinal)) throw new IOException("unc");
        var test = Path.Join(root, ".cloudsync-probe-" + Guid.NewGuid().ToString("N"));
        using var probe = new FileStream(test, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }
    public static void Space(string path, long bytes)
    {
        var drive = DriveInfo.GetDrives().Where(d => Within(path, d.Name)).OrderByDescending(d => d.Name.Length).First();
        if (!drive.IsReady || drive.AvailableFreeSpace < bytes + 1024 * 1024) throw new IOException("space");
    }
    public static FileAttributes? Attributes(string path)
    {
        try
        {
            var a = File.GetAttributes(path);
            if ((a & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) throw new IOException("link");
            if (!a.HasFlag(FileAttributes.Directory)) FileSafety.Regular(path);
            return a;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    public static string FileAt(string root, string relative, bool make = false)
    {
        Format.Check(relative);
        SafeRoot(root);
        var path = root;
        var parts = relative.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            path = Path.Combine(path, parts[i]);
            var a = Attributes(path);
            if (i < parts.Length - 1)
            {
                if (a == null && make) { Directory.CreateDirectory(path); SafeRoot(path); }
                else if (a != null && !a.Value.HasFlag(FileAttributes.Directory)) throw new IOException("parent");
            }
            else if (a?.HasFlag(FileAttributes.Directory) == true) throw new IOException("directory");
        }
        if (!Within(path, root)) throw new IOException("escape");
        return path;
    }
    public static string HashFile(string path)
    {
        using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Format.Digest(input);
    }
    public static Entry[] Scan(string root, string[] patterns, List<string>? excluded = null)
    {
        SafeRoot(root);
        var masks = new Masks(patterns);
        var files = new List<Entry>();
        long total = 0;
        void Walk(string here, string prefix)
        {
            SafeRoot(here);
            foreach (var p in Directory.EnumerateFileSystemEntries(here))
            {
                string rel = prefix + Path.GetFileName(p);
                if (OperatingSystem.IsMacOS()) rel = rel.Normalize();
                Format.Check(rel);
                var attr = Attributes(p) ?? throw new IOException("changed");
                if (attr.HasFlag(FileAttributes.Directory)) Walk(p, rel + "/");
                else if (masks.Match(rel)) excluded?.Add(rel);
                else
                {
                    long size = new FileInfo(p).Length;
                    if (files.Count >= Format.MaxCount || size > Format.MaxBytes - total) throw new InvalidDataException("limit");
                    total += size;
                    files.Add(new(rel, size, HashFile(FileAt(root, rel))));
                }
            }
        }
        Walk(root, "");
        Format.Tree(files);
        return [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)];
    }
    public static void Transfer(Stream input, Stream output, long expected, string? hash = null)
    {
        using var digest = hash == null ? null : System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        while (expected > 0)
        {
            int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, expected));
            if (read == 0) throw new InvalidDataException("short");
            digest?.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
            expected -= read;
        }
        if (input.ReadByte() != -1 || digest != null && Convert.ToHexStringLower(digest.GetHashAndReset()) != hash) throw new InvalidDataException("long");
    }
    public static void Copy(string root, string dest, Entry[] entries)
    {
        Directory.CreateDirectory(dest);
        foreach (var f in entries)
        {
            var path = FileAt(dest, f.Path, true);
            using (var src = File.OpenRead(FileAt(root, f.Path)))
            using (var dst = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { Transfer(src, dst, f.Size, f.Sha256); dst.Flush(true); }
            if (HashFile(path) != f.Sha256) throw new IOException("changed");
        }
        if (Format.Tree(Scan(dest, [])) != Format.Tree(entries)) throw new IOException("copy");
    }
    public static string Pack(string root, Entry[] entries, string zip)
    {
        using (var stream = new FileStream(zip, FileMode.CreateNew))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            foreach (var f in entries)
            {
                using var src = File.OpenRead(FileAt(root, f.Path));
                using var dst = archive.CreateEntry(f.Path, CompressionLevel.Fastest).Open();
                Transfer(src, dst, f.Size, f.Sha256);
            }
        if (new FileInfo(zip).Length > Format.MaxZip) throw new InvalidDataException("limit");
        return HashFile(zip);
    }
    public static void Extract(Snapshot snapshot, string zip, string target)
    {
        snapshot.Validate();
        if (new FileInfo(zip).Length > Format.MaxZip || HashFile(zip) != snapshot.ArchiveSha256)
            throw new InvalidDataException("zip");
        Directory.CreateDirectory(target);
        if (Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException("occupied");
        FileSafety.ZipDirectory(zip, snapshot.Files.Length);
        using var archive = ZipFile.OpenRead(zip);
        var files = snapshot.Files.ToDictionary(e => e.Path);
        if (archive.Entries.Count != files.Count) throw new InvalidDataException("count");
        foreach (var e in archive.Entries)
        {
            int kind = (e.ExternalAttributes >> 16) & 0xf000;
            if (kind is not (0 or 0x8000) || (e.ExternalAttributes & 0x410) != 0 ||
                !files.Remove(e.FullName, out var f) || e.Length != f.Size) throw new InvalidDataException("entry");
            string path = FileAt(target, f.Path, true);
            using (var input = e.Open())
            using (var output = new FileStream(path, FileMode.CreateNew))
                Transfer(input, output, f.Size);
            if (HashFile(path) != f.Sha256) throw new InvalidDataException("hash");
        }
        if (files.Count != 0 || Format.Tree(Scan(target, [])) != snapshot.TreeSha256) throw new InvalidDataException("tree");
    }
}
