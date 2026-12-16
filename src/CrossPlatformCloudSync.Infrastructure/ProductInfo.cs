namespace CrossPlatformCloudSync.Infrastructure;

public static class ProductInfo
{
    public const string Name = "Cross Platform Cloud Sync";
    public const string AppId = "CrossPlatformCloudSync";
    public const string DatabaseName = "state.db";

    // Order matches the previous release. Never migrate a journal or a vault on a name change.
    public static string ProfilePath(string parent)
    {
        foreach (string name in new[] { "GameSync", "CloudSync" })
        {
            string candidate = Path.Join(parent, name);
            if (File.Exists(Path.Join(candidate, DatabaseName))) return candidate;
        }
        return Path.Join(parent, AppId);
    }

    public static string ServiceName(string profile) => Path.GetFileName(Path.TrimEndingDirectorySeparator(profile)) switch
    {
        "GameSync" => "GameSync",
        "CloudSync" => "CloudSync",
        _ => AppId
    };
}
