using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using CrossPlatformCloudSync.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CrossPlatformCloudSync.Desktop;

internal static class Program
{
    internal static bool ExportIcon { get; private set; }
    public static bool Smoke { get; private set; }
    public static string Data { get; private set; } = null!;
    [STAThread]
    internal static void Main(string[] args)
    {
        Smoke = args.Contains("--smoke");
        ExportIcon = Smoke && args.Contains("--export-icon");
        Data = Smoke ? Directory.CreateTempSubdirectory("crossplatformcloudsync-smoke-").FullName :
            ProfileDatabase.ProfileDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create));
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        if (Smoke) Console.WriteLine(Data);
        var status = SingleInstance.Enter(Data, out var lease);
        using var instance = lease;
        if (status == LaunchStatus.Forwarded) return;
        if (status != LaunchStatus.Open)
        {
            if (Smoke) throw new IOException("Cannot open the isolated test profile.");
            Start(() => MainWindow.StartupNotice(status));
            return;
        }
        using var services = new ServiceCollection()
            .AddSingleton(new ProfileDatabase(Data))
            .AddSingleton<ICredentialVault>(new CredentialVault(Data))
            .AddSingleton(_ => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) })
            .AddSingleton(p => new DriveConnection(p.GetRequiredService<HttpClient>(), p.GetRequiredService<ICredentialVault>(),
                Path.Join(Smoke ? Data : AppContext.BaseDirectory, "oauth.json")))
            .AddSingleton<Action<bool>>(Integration.AutoStart)
            .AddSingleton<MainViewModel>()
            .BuildServiceProvider();
        var model = services.GetRequiredService<MainViewModel>();
        Start(() => new MainWindow(model) { CaptureLayouts = Smoke });
    }

    static void Start(Func<Window> createWindow)
    {
        AppBuilder.Configure(() => new App(createWindow)).UsePlatformDetect().StartWithClassicDesktopLifetime([]);
    }
}
public sealed class App(Func<Window> createWindow) : Application
{
    public override void Initialize()
    {
        Name = ProductInfo.Name;
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Resources["SystemAccentColor"] = Avalonia.Media.Color.Parse("#62E1CE");
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = createWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
