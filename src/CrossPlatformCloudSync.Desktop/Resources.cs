using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;
using System.Text.Json;

namespace CrossPlatformCloudSync.Desktop;

public static class Resources
{
    static readonly Dictionary<string, string> Text = JsonSerializer.Deserialize<Dictionary<string, string>>(
        typeof(Resources).Assembly.GetManifestResourceStream("CrossPlatformCloudSync.Desktop.en.json")!)!;
    internal static IEnumerable<string> Labels => Text.Values;
    public static bool Contains(string id) => Text.ContainsKey(id);
    public static string T(string id) => Text.GetValueOrDefault(id, id);
    public static string Size(long n) => n switch
    {
        < 1024 => $"{n:N0} B",
        < 1048576 => $"{n / 1024d:0.#} KiB",
        < 1073741824 => $"{n / 1048576d:0.#} MiB",
        _ => $"{n / 1073741824d:0.##} GiB"
    };
    public static string HelpFor(string key) => Text.GetValueOrDefault(key + "Help", T(key));
    public static string DeviceLabel(Snapshot s) => Device.DisplayName(s.DeviceId, s.DeviceName);
    public static string Date(DateTimeOffset? t) => t?.ToLocalTime().ToString("MMM d, yyyy  ·  HH:mm") ?? T("NoDate");
}
