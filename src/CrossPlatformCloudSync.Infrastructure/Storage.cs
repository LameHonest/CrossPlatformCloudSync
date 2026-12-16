using CrossPlatformCloudSync.Core;
using System.Text.Json;

namespace CrossPlatformCloudSync.Infrastructure;

public record ObjectInfo(string Id, [property: System.Text.Json.Serialization.JsonPropertyName("game")] Guid FolderId, Guid Snapshot, bool Manifest, long Size, string? Digest = null);
public interface IVersionStore
{
    Task<ObjectInfo[]> List(CancellationToken ct);
    Task<ObjectInfo?> Find(string id, CancellationToken ct);
    Task<string[]> Allocate(CancellationToken ct);
    Task<byte[]> Manifest(string id, CancellationToken ct);
    Task Download(string id, string destination, CancellationToken ct);
    Task Put(ObjectInfo file, string name, string path, CancellationToken ct);
    Task Trash(ObjectInfo file, CancellationToken ct);
}
public class FolderStore(string root) : IVersionStore
{
    // Early filesystem stores emitted PascalCase keys while profile JSON used camelCase.
    static readonly JsonSerializerOptions Metadata = new() { PropertyNameCaseInsensitive = true, AllowDuplicateProperties = false };
    static ObjectInfo ReadMetadata(string path) =>
        JsonSerializer.Deserialize<ObjectInfo>(File.ReadAllText(path), Metadata) ?? throw new InvalidDataException("metadata");

    string Location(string id) => Format.Id(id) ? Path.Combine(root, id) : throw new InvalidDataException();
    public virtual Task<ObjectInfo[]> List(CancellationToken ct) => Task.FromResult(Directory.EnumerateFiles(root, "*.meta")
        .Select(p => ReadMetadata(p)).Where(o => File.Exists(Location(o.Id))).ToArray());
    public Task<ObjectInfo?> Find(string id, CancellationToken ct) => Task.FromResult(File.Exists(Location(id) + ".meta") && File.Exists(Location(id)) ?
        ReadMetadata(Location(id) + ".meta") : null);
    public Task<string[]> Allocate(CancellationToken ct) => Task.FromResult(new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") });
    public Task<byte[]> Manifest(string id, CancellationToken ct) => new FileInfo(Location(id)).Length <= Format.MaxJson ?
        File.ReadAllBytesAsync(Location(id), ct) : throw new InvalidDataException();
    public Task Download(string id, string destination, CancellationToken ct)
    {
        if (new FileInfo(Location(id)).Length > Format.MaxZip) throw new InvalidDataException();
        File.Copy(Location(id), destination);
        return Task.CompletedTask;
    }
    public virtual Task Put(ObjectInfo file, string name, string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var dest = Location(file.Id);
        if (!File.Exists(dest)) File.Copy(path, dest);
        if (FileTree.HashFile(dest) != file.Digest) throw new InvalidDataException("duplicate");
        if (!File.Exists(dest + ".meta"))
        {
            var temp = dest + "." + Guid.NewGuid();
            File.WriteAllText(temp, JsonSerializer.Serialize(file));
            File.Move(temp, dest + ".meta");
        }
        return Task.CompletedTask;
    }
    public Task Trash(ObjectInfo file, CancellationToken ct)
    {
        if (file.Manifest) throw new InvalidOperationException();
        File.Move(Location(file.Id), Location(file.Id) + ".trash");
        return Task.CompletedTask;
    }
}
