using CrossPlatformCloudSync.Core;
using CrossPlatformCloudSync.Infrastructure;

namespace CrossPlatformCloudSync.Desktop;

public sealed class DriveConnection(HttpClient http, ICredentialVault vault, string configurationPath)
{
    public bool Configured => ClientConfig.IsConfigured(configurationPath);

    public OAuth CreateClient() => new(http, ClientConfig.Load(configurationPath), vault);

    public IVersionStore OpenStore(OAuth client, string account) => new GoogleDriveStore(http, client.Token, account);
}
