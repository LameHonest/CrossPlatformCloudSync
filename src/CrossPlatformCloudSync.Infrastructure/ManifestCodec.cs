using System.Text.Json;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

// A single encoding for cached, uploaded and recovered v1 manifests.
internal static class ManifestCodec
{
    public static byte[] Encode(Snapshot version) => JsonSerializer.SerializeToUtf8Bytes(version, Format.Json);

    public static Snapshot Decode(byte[] bytes)
    {
        var snapshot = JsonSerializer.Deserialize<Snapshot>(bytes, Format.Json) ?? throw new InvalidDataException();
        snapshot.Validate();
        return snapshot;
    }

    public static bool Matches(Snapshot left, Snapshot right) => Encode(left).AsSpan().SequenceEqual(Encode(right));
}
