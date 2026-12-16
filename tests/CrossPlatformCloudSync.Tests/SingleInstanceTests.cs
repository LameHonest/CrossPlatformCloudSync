using CrossPlatformCloudSync.Desktop;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[Trait("Category", "Integration")]
public sealed class SingleInstanceTests : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("sync-instance-");
    public void Dispose() => temp.Delete(true);

    [Theory]
    [InlineData("access")]
    [InlineData("timeout")]
    [InlineData("disconnect")]
    public void FailedActivationNeverOpensAnotherUsersProfile(string reason)
    {
        var directory = temp.FullName;
        using var owner = File.Open(Path.Join(directory, "instance.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var status = SingleInstance.Enter(directory, out var duplicate, _ => throw reason switch
        {
            "access" => new UnauthorizedAccessException(),
            "timeout" => new TimeoutException(),
            _ => new IOException()
        });
        Assert.Equal(LaunchStatus.Busy, status);
        Assert.Null(duplicate);
        Assert.Single(temp.GetFiles());
        Assert.True(owner.CanWrite);
    }

    [Fact]
    public void OwnerExitingDuringActivationAllowsExactlyOneSuccessor()
    {
        var directory = temp.FullName;
        using var owner = File.Open(Path.Join(directory, "instance.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var status = SingleInstance.Enter(directory, out var successor, _ =>
        {
            owner.Dispose();
            throw new IOException();
        });
        using (successor)
        {
            Assert.Equal(LaunchStatus.Open, status);
            Assert.NotNull(successor);
            Assert.Equal(LaunchStatus.Busy, SingleInstance.Enter(directory, out var duplicate, _ => throw new TimeoutException()));
            Assert.Null(duplicate);
        }
    }

    [Fact]
    public void InaccessibleDirectoryIsNotTreatedAsARunningCopy()
    {
        var path = Path.Join(temp.FullName, "occupied");
        File.WriteAllText(path, "unchanged");
        var status = SingleInstance.Enter(path, out var lease, _ => Assert.Fail("Unexpected activation"));
        Assert.Equal(LaunchStatus.Unavailable, status);
        Assert.Null(lease);
        Assert.Equal("unchanged", File.ReadAllText(path));
    }
}
