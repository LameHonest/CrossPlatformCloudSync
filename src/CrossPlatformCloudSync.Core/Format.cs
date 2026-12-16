using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrossPlatformCloudSync.Core;

public record Entry(string Path, long Size, string Sha256);
// These names are part of the v1 manifest format and its byte-level comparisons.
public record Snapshot(int SchemaVersion,
    [property: System.Text.Json.Serialization.JsonPropertyName("gameId")] Guid FolderId,
    [property: System.Text.Json.Serialization.JsonPropertyName("gameName")] string FolderName,
    Guid SnapshotId, Guid[] Parents,
    Guid DeviceId, string DeviceName, DateTimeOffset CreatedUtc, string[] ExcludePatterns,
    string ArchiveFileId, string ArchiveSha256, string TreeSha256, Entry[] Files)
{
    public void Validate()
    {
        if (SchemaVersion != 1 || FolderId == default || SnapshotId == default || DeviceId == default ||
            Parents == null || Parents.Contains(Guid.Empty) || Parents.Distinct().Count() != Parents.Length ||
            !Format.Label(FolderName) || !Format.Label(DeviceName) || !Format.Id(ArchiveFileId) ||
            !Format.Hash(ArchiveSha256) || Files == null || Files.Length == 0 || ExcludePatterns == null)
            throw new InvalidDataException("manifest");
        var masks = new Masks(ExcludePatterns);
        if (!masks.Patterns.SequenceEqual(ExcludePatterns) || Format.Tree(Files) != TreeSha256 ||
            Files.Any(f => masks.Match(f.Path))) throw new InvalidDataException("manifest");
    }
}
public static class Format
{
    public const long MaxBytes = 2L << 30, MaxZip = MaxBytes + (32 << 20), MaxJson = 8 << 20;
    public const int MaxCount = 10000;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false
    };
    public static string Digest(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
    public static bool Hash(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigit);
    public static bool Id(string? s) => s is { Length: > 0 and <= 256 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    public static bool Label(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 120 &&
        !s.Any(char.IsControl) && s.IndexOfAny(['/', '\\', ':']) < 0;
    static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]|CONIN\$|CONOUT\$)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static void Check(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 2048 || !path.IsNormalized() ||
            path.Any(char.IsControl) || path.IndexOfAny(['\\', ':', '<', '>', '"', '|', '?', '*']) >= 0)
            throw new InvalidDataException("path");
        var parts = path.Split('/');
        if (parts.Length > 128 || parts.Any(p => p.Length is 0 or > 255 || p[^1] is '.' or ' ' ||
            Reserved.IsMatch(p.Split('.')[0].TrimEnd()))) throw new InvalidDataException("path");
    }
    public static string Tree(IEnumerable<Entry> entries)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var seen = new Dictionary<string, (string Path, bool File)>(StringComparer.OrdinalIgnoreCase);
        Span<byte> buf = stackalloc byte[8];
        long total = 0;
        int count = 0;
        foreach (var file in entries.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            Check(file.Path);
            if (++count > MaxCount || file.Size < 0 || file.Size > MaxBytes - total || !Hash(file.Sha256))
                throw new InvalidDataException("limit");
            total += file.Size;
            string key = "";
            foreach (var part in file.Path.Split('/'))
            {
                key = key.Length == 0 ? part : key + "/" + part;
                bool leaf = key == file.Path;
                if (seen.TryGetValue(key, out var prev) && (prev.File || leaf || prev.Path != key))
                    throw new InvalidDataException("collision");
                seen[key] = (key, leaf);
            }
            var name = Encoding.UTF8.GetBytes(file.Path);
            BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)name.Length);
            sha.AppendData(buf[..4]);
            sha.AppendData(name);
            BinaryPrimitives.WriteUInt64BigEndian(buf, (ulong)file.Size);
            sha.AppendData(buf);
            sha.AppendData(Convert.FromHexString(file.Sha256));
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }
}
public sealed class Masks
{
    public string[] Patterns { get; }
    readonly Regex[] rules;
    public Masks(IEnumerable<string> patterns)
    {
        Patterns = patterns.Select(x => x.Trim().Normalize()).Where(x => x != "").Distinct().Order(StringComparer.Ordinal).ToArray();
        if (Patterns.Length > 64) throw new InvalidDataException("mask");
        rules = Patterns.Select(p =>
        {
            if (p.Length > 200 || p.Contains('\\') || p.Contains(':') || p.Split('/').Any(s => s is "." or ".." or ""))
                throw new InvalidDataException("mask");
            string body = Regex.Escape(p).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*")
                .Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
            return new Regex("^" + (p.Contains('/') ? "" : "(?:.*/)?") + body + "$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        }).ToArray();
    }
    public bool Match(string path) => rules.Any(r => r.IsMatch(path));
}
