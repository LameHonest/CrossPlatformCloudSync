using CrossPlatformCloudSync.Infrastructure;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using static CrossPlatformCloudSync.Desktop.Resources;

namespace CrossPlatformCloudSync.Desktop;

internal static class Integration
{
    public static void AutoStart(bool value)
    {
        var exe = AppHost(Environment.ProcessPath!, AppContext.BaseDirectory, OperatingSystem.IsWindows());
        if (OperatingSystem.IsWindows())
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (value) key.SetValue(ProductInfo.AppId, "\"" + exe + "\"");
            else key.DeleteValue(ProductInfo.AppId, false);
            if (key.GetValue("CloudSync") is string old &&
                Path.GetFileName(old.Trim('"')).Equals("CloudSync.exe", StringComparison.OrdinalIgnoreCase))
                key.DeleteValue("CloudSync", false);
            if (key.GetValue("GameSync") is string previous &&
                Path.GetFileName(previous.Trim('"')).Equals("GameSync.Desktop.exe", StringComparison.OrdinalIgnoreCase))
                key.DeleteValue("GameSync", false);
            return;
        }
        bool mac = OperatingSystem.IsMacOS();
        var home = Environment.GetFolderPath(mac ? Environment.SpecialFolder.UserProfile : Environment.SpecialFolder.ApplicationData);
        RegisterUnix(value, mac, home, exe, ProductInfo.ServiceName(Program.Data));
    }

    internal static string AppHost(string process, string directory, bool windows) =>
        Path.GetFileNameWithoutExtension(process) == "dotnet"
            ? Path.Join(directory, windows ? ProductInfo.AppId + ".exe" : ProductInfo.AppId) : process;

    internal static void RegisterUnix(bool value, bool mac, string home, string exe, string profileName)
    {
        if (exe.IndexOfAny(['\n', '\r', '\0']) >= 0) throw new InvalidDataException("path");
        var registration = ProductInfo.ServiceName(profileName).ToLowerInvariant();
        var file = mac ? Path.Join(home, $"Library/LaunchAgents/org.{registration}.desktop.plist") :
            Path.Join(home, $"autostart/{registration}.desktop");
        if (!value) { if (File.Exists(file)) File.Delete(file); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var escaped = exe.Replace("\\", "\\\\\\\\").Replace("\"", "\\\"").Replace("$", "\\$").Replace("\u0060", "\\\u0060").Replace("%", "%%");
        File.WriteAllText(file, mac ?
            $"<plist version=\"1.0\"><dict><key>Label</key><string>org.{registration}.desktop</string><key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(exe)}</string></array><key>RunAtLoad</key><true/></dict></plist>" :
            $"[Desktop Entry]\nType=Application\nName={ProductInfo.Name}\nExec=\"{escaped}\"\nTerminal=false\n");
    }

}
public sealed partial class MainWindow
{
    bool quitting;
    TrayIcon? tray;
    readonly CancellationTokenSource lifetime = new();
    async void Reveal()
    {
        if (quitting) return;
        Show(); WindowState = WindowState.Normal; Activate();
        if (!working) { state = await vm.Read(); Render(); }
    }
    void Integrate()
    {
        Icon = Artwork.Icon();
        if (Program.Smoke) return;
        _ = Task.Run(() => SingleInstance.Listen(Program.Data, Reveal, lifetime.Token));
        var show = new NativeMenuItem(T("Show"));
        show.Click += (_, _) => Reveal();
        var exit = new NativeMenuItem(T("Exit"));
        exit.Click += async (_, _) => await Quit();
        tray = new TrayIcon { Icon = Icon, ToolTipText = T("App"), Menu = new NativeMenu { Items = { show, exit } }, IsVisible = true };
        tray.Clicked += (_, _) => Reveal();
        Closing += (_, e) =>
        {
            if (quitting) return;
            e.Cancel = true;
            if (state?.Options.Hide == true) Hide();
            else { loginCancel?.Cancel(); Dispatcher.UIThread.Post(async () => await Quit()); }
        };
        Closed += (_, _) => { lifetime.Cancel(); tray.Dispose(); };
    }
}
