using System.Globalization;
using CrossPlatformCloudSync.Desktop;
using Xunit;

namespace CrossPlatformCloudSync.Tests;

[CollectionDefinition("Desktop process", DisableParallelization = true)]
public class DesktopProcessCollection { }

sealed class WindowsDesktopFactAttribute : FactAttribute
{
    public WindowsDesktopFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Requires the Windows desktop and an STA thread.";
    }
}

[Collection("Desktop process")]
[Trait("Category", "Integration")]
public sealed partial class DesktopLayoutTests
{
    [WindowsDesktopFact]
    public async Task DesktopUsesIsolatedProfileAndRendersResponsiveLayouts()
    {
        Exception? interactionFailure = null;
        var culture = CultureInfo.DefaultThreadCurrentCulture;
        var uiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ui = new Thread(() =>
        {
            MainWindow.VerifyInteractions = async () =>
            {
                try { await VerifyWorkflows(); }
                catch (Exception e) { interactionFailure = e; }
            };
            try { Program.Main(["--smoke", "--export-icon"]); finished.TrySetResult(); }
            catch (Exception e) { finished.TrySetException(e); }
            finally { MainWindow.VerifyInteractions = null; }
        })
        { IsBackground = true };
        if (OperatingSystem.IsWindows()) ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        try
        {
            await finished.Task.WaitAsync(TimeSpan.FromMinutes(2));
            if (interactionFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(interactionFailure).Throw();
            Assert.True(Program.Smoke);
            using var icon = new BinaryReader(File.OpenRead(Path.Join(Program.Data, "CrossPlatformCloudSync.ico")));
            Assert.Equal(0, icon.ReadUInt16());
            Assert.Equal(1, icon.ReadUInt16());
            Assert.Equal(7, icon.ReadUInt16());
            Assert.StartsWith("crossplatformcloudsync-smoke-", Path.GetFileName(Program.Data), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Join(Program.Data, "oauth.json")));
            Assert.Empty(Directory.GetFiles(Program.Data, "*.dpapi"));
            foreach (var name in new[] { "CrossPlatformCloudSync", "window", "empty-853", "library-1280", "Settings", "Resolve-small", "Cleanup-desktop" })
            {
                using var file = File.OpenRead(Path.Join(Program.Data, name + ".png"));
                var signature = new byte[8];
                file.ReadExactly(signature);
                Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, signature);
            }
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
            if (finished.Task.IsCompleted && Program.Smoke && Path.GetDirectoryName(Program.Data) == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                && Path.GetFileName(Program.Data).StartsWith("crossplatformcloudsync-smoke-", StringComparison.Ordinal))
                Directory.Delete(Program.Data, true);
        }
    }
}
