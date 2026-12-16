<p align="center">
  <img src="src/CrossPlatformCloudSync.Desktop/Assets/CrossPlatformCloudSync.png" width="84" alt="">
</p>

<h1 align="center">Cross Platform Cloud Sync</h1>

<p align="center">
  Sync selected folders between computers through your own Google Drive.<br>
  Review conflicting edits, keep local backups, and restore earlier versions.
</p>

<p align="center">
  <a href="https://github.com/LameHonest/CrossPlatformCloudSync/releases">Downloads</a> ·
  <a href="#get-started">Get started</a> ·
  <a href="docs/guide.md">User guide</a> ·
  <a href="docs/google.md">Google Drive setup</a> ·
  <a href="#build-from-source">Build from source</a> ·
  <a href="docs/testing.md">Testing</a>
</p>

<picture>
  <source media="(prefers-reduced-motion: no-preference)" type="image/webp" srcset="docs/images/welcome.webp">
  <img src="docs/images/welcome.png" alt="Cross Platform Cloud Sync welcome screen with a pixel-art workspace overlooking a lake">
</picture>

**Preview · Windows · Linux · macOS · Steam Deck Desktop Mode**

[![Build and tests](https://github.com/LameHonest/CrossPlatformCloudSync/actions/workflows/ci.yml/badge.svg)](https://github.com/LameHonest/CrossPlatformCloudSync/actions/workflows/ci.yml)

Keep a writing project on a laptop and a desktop, even when the folders have different names or locations. Cross Platform Cloud Sync runs in your desktop session. It talks directly to Google Drive without a separate sync server. You can inspect and download the ZIP archives and their file lists from Drive.

This is a development preview. Use copies of sample files first. See the [release checklist](docs/release.md) for platform testing and known limitations.

## Get started

For a source checkout, [build the app](#build-from-source) first. For a self-contained preview, extract the entire archive for your platform. Keep the launcher and its libraries together.

| System | Package | Open |
| --- | --- | --- |
| Windows x64 | `CrossPlatformCloudSync-win-x64.zip` | `CrossPlatformCloudSync.exe` |
| Linux x64 and Steam Deck | `CrossPlatformCloudSync-linux-x64.tar.gz` | `./CrossPlatformCloudSync` |
| macOS on Apple silicon | `CrossPlatformCloudSync-osx-arm64.zip` | `./CrossPlatformCloudSync` |
| macOS on Intel | `CrossPlatformCloudSync-osx-x64.zip` | `./CrossPlatformCloudSync` |

1. **Connect your account.** Follow [Google Drive setup](docs/google.md) to create a desktop OAuth client. Put `oauth.json` beside the launcher. Choose **Connect Google Drive** and sign in through your browser.
2. **Add a folder.** On the first computer, choose **Add folder**, select a folder with a sample document and review which files will be included. Wait for **Synced**.
3. **Choose where to receive it.** On the other computer, use the same Google project and account. Select **Cloud only → Choose folder** and choose an empty local directory.
4. **Check the round trip.** Edit the sample on the second device, close the editor and wait for sync. Check the contents on the first device.

![Folders at 1280 by 800 showing a conflict, a cloud-only folder and a paused folder](docs/images/folders.png)

## When both copies change

The app compares file contents and version ancestry. If two devices changed the same folder independently, you decide what to keep. Inspect each version, export copies to separate empty folders, or choose **Decide later** to pause that folder. A timestamp alone never resolves a conflict.

| Compare local and cloud changes | Restore a previous version |
| --- | --- |
| [![Side-by-side version comparison](docs/images/compare.png)](docs/images/compare.png) | [![Version history with restore and storage actions](docs/images/history.png)](docs/images/history.png) |

Before replacing files, the app verifies a local backup. An interrupted update leaves a recovery journal. If an unexpected edit prevents safe recovery, preserve the current files and [review the recovery steps](docs/recovery.md).

## Using a small display

The sidebar collapses to icons on narrow screens. Press **Ctrl+F** to search, **F5** to check all folders and **Escape** to close a dialog. See the [Steam Deck instructions](docs/guide.md#steam-deck-in-desktop-mode) for setup in Desktop Mode.

![Compact folder view with a collapsed sidebar at 853 by 533](docs/images/compact.png)

<details>
<summary>More screenshots from the desktop app</summary>

![Adding the first folder](docs/images/first-folder.png)

![Recent uploads by device](docs/images/activity.png)

![Device, polling, startup and account settings](docs/images/settings.png)

</details>

All screenshots use synthetic folders, devices and account data.

## What travels to Drive

- Each published version contains a full ZIP and a JSON manifest with relative paths, file sizes and SHA-256 hashes. Each version supports up to **10,000 files and 2 GiB** before compression.
- Uploads use your storage quota. **Manage storage** lets you review eligible old archives before moving them to Drive trash.
- The app requests [Google’s drive.file scope](https://developers.google.com/workspace/drive/api/guides/api-specific-auth). It does not add end-to-end encryption. Keep an independent backup of important data.
- Desktop credentials use Windows DPAPI, macOS Keychain or Linux Secret Service. If persistent storage is unavailable, you can use a session-only login. See the [security policy](SECURITY.md).

## Build from source

Use the .NET 10 SDK with the net10.0 targeting pack. Place a local `oauth.json` beside `CrossPlatformCloudSync.slnx` if you want to sign in. Building and testing work without it.

```sh
dotnet restore CrossPlatformCloudSync.slnx --locked-mode
dotnet build CrossPlatformCloudSync.slnx -c Release --no-restore
dotnet run --project src/CrossPlatformCloudSync.Desktop -c Release --no-build
```

To run the tests, use the command below. Windows desktop checks briefly open isolated application windows.

```sh
dotnet test tests/CrossPlatformCloudSync.Tests -c Release --no-build
```

For the line and branch report, run `pwsh -File scripts/coverage.ps1` or double-click `Run-Tests.cmd` on Windows. The strict check requires 100% coverage and currently reports gaps. [Testing](docs/testing.md) explains the measurement and the separate report-only option.

## Project information

[Architecture](docs/architecture.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Release checklist](docs/release.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)

## License

Free to use under the [MIT license with Commons Clause v1.0](LICENSE). Keep the notices with any copies. The Commons Clause restricts selling the software. See [licensing and attribution](docs/licensing.md).
