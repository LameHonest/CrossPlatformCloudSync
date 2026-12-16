# Cross Platform Cloud Sync 0.1.0-preview.1

Sync selected folders directly through your Google Drive across Windows, Linux, Steam Deck Desktop Mode and macOS. Compare both sides of a conflict, export either copy and restore a verified earlier version.

## Download

| Platform | Archive |
| --- | --- |
| Windows x64 | `CrossPlatformCloudSync-win-x64.zip` |
| Linux x64 and Steam Deck | `CrossPlatformCloudSync-linux-x64.tar.gz` or `CrossPlatformCloudSync-linux-x64.zip` |
| macOS on Apple silicon | `CrossPlatformCloudSync-osx-arm64.zip` |
| macOS on Intel | `CrossPlatformCloudSync-osx-x64.zip` |

Check the archive against `SHA256SUMS.txt` and extract the entire package. GitHub's automatic source archives contain the source code.

## First run

The app needs your own Google Desktop OAuth client. Follow the included `google.md` guide. Place your local `oauth.json` next to the launcher and use the same project on all devices. No OAuth credentials are distributed.

When upgrading, quit the previous copy and back up your files first. Keep your existing profile, Google account and client. Extract the new version into a clean directory.

## Preview limitations

- Builds are unsigned. macOS binaries are not notarized.
- Try disposable files first and maintain an independent backup. Actual multi-device Drive exchange and physical Steam Deck controls still require manual testing.
- The test suite uses simulated Google responses. Whole-application coverage is below 100%.
- Each version sends a full ZIP and a manifest to your own Drive without additional end-to-end encryption.
- Free to use under the included MIT license with the Commons Clause v1.0 condition.
