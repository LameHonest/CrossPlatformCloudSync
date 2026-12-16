using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;

namespace CrossPlatformCloudSync.Desktop;

public record Options(int Seconds = 60, bool Startup = false, bool Hide = false)
{
    public static bool IsValidInterval(int seconds) => seconds is >= 15 and <= 3600;
}
public record Row(Guid FolderId, string Name, Binding? Binding, Snapshot? Latest, Status State);
public record BackupGroup(Guid FolderId, string Path, int Count, DateTime Last);
public record Screen(string? User, Row[] Folders, string? Error, string? Cache, Options Options, Device Device, bool Temporary, bool Configured)
{
    public Snapshot[] Activity { get; init; } = [];
    public BackupGroup[] Backups { get; init; } = [];
}
