using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

internal static class FileSafety
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetLongPathName(string path, StringBuilder result, uint length);
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    static extern int LinuxStat(int dir, string path, int flags, uint mask, [Out] byte[] buffer);
    [DllImport("libSystem.B.dylib", EntryPoint = "lstat$INODE64", SetLastError = true)]
    static extern int DarwinStat64(string path, [Out] byte[] buffer);
    [DllImport("libSystem.B.dylib", EntryPoint = "lstat", SetLastError = true)]
    static extern int DarwinStat(string path, [Out] byte[] buffer);
    public static string Canonical(string path)
    {
        var full = FileTree.Full(path);
        if (!OperatingSystem.IsWindows()) return full;
        var result = new StringBuilder(32768);
        var n = GetLongPathName(full, result, (uint)result.Capacity);
        if (n == 0 || n >= result.Capacity) throw new IOException("canonical");
        return result.ToString();
    }
    public static void Regular(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        byte[] buffer = new byte[256];
        if (OperatingSystem.IsLinux())
        {
            // AT_SYMLINK_NOFOLLOW and STATX_TYPE. Reject FIFOs, sockets and devices before opening them.
            if (LinuxStat(-100, path, 0x100, 1, buffer) != 0 || (BitConverter.ToUInt16(buffer, 28) & 0xf000) != 0x8000)
                throw new IOException("type");
        }
        else if (OperatingSystem.IsMacOS())
        {
            int rc = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? DarwinStat64(path, buffer) : DarwinStat(path, buffer);
            if (rc != 0 || (BitConverter.ToUInt16(buffer, 4) & 0xf000) != 0x8000) throw new IOException("type");
        }
    }

    public static void ZipDirectory(string path, int expected)
    {
        // v1 produces single-volume ZIPs below 4 GiB. Bound the central directory before ZipArchive allocates entries.
        using var input = File.OpenRead(path);
        if (input.Length < 22) throw new InvalidDataException("zip");
        int length = (int)Math.Min(input.Length, 65557);
        var tail = new byte[length];
        input.Seek(-length, SeekOrigin.End);
        input.ReadExactly(tail);
        for (int i = length - 22; i >= 0; i--)
        {
            var row = tail.AsSpan(i);
            if (BinaryPrimitives.ReadUInt32LittleEndian(row) != 0x06054b50 ||
                BinaryPrimitives.ReadUInt16LittleEndian(row[20..]) != row.Length - 22) continue;
            long size = BinaryPrimitives.ReadUInt32LittleEndian(row[12..]);
            long start = BinaryPrimitives.ReadUInt32LittleEndian(row[16..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(row[4..]) != 0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(row[8..]) != expected ||
                BinaryPrimitives.ReadUInt16LittleEndian(row[10..]) != expected ||
                size > Format.MaxJson + 2 * 1024 * 1024 || size + start != input.Length - row.Length)
                throw new InvalidDataException("zip");
            input.Position = start;
            Span<byte> entry = stackalloc byte[46];
            for (int j = 0; j < expected; j++)
            {
                input.ReadExactly(entry);
                if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 0x02014b50 ||
                    (BinaryPrimitives.ReadUInt16LittleEndian(entry[8..]) & 1) != 0) throw new InvalidDataException("zip");
                input.Position += BinaryPrimitives.ReadUInt16LittleEndian(entry[28..]) +
                    BinaryPrimitives.ReadUInt16LittleEndian(entry[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(entry[32..]);
            }
            if (input.Position != start + size) throw new InvalidDataException("zip");
            return;
        }
        throw new InvalidDataException("zip");
    }
}
