# Cross Platform Cloud Sync

Sync ordinary folders between computers through your own Google Drive. Keep the app running in your desktop session on each device. Each new version uploads a full ZIP archive and a small JSON manifest. A version can contain up to 10,000 files and 2 GiB of uncompressed data. Storage counts against your Drive quota.

## Start the app

Extract the whole package into a writable directory. Keep the executable and its libraries together. Preview builds are unsigned, and macOS builds have not been notarized. Check the archive checksum against a trusted copy of `SHA256SUMS.txt` before opening it.

| Platform | Launcher |
| --- | --- |
| Windows x64 | Double-click `CrossPlatformCloudSync.exe`. |
| Linux x64 | Allow execution of `CrossPlatformCloudSync`, then run `./CrossPlatformCloudSync` from a graphical session. |
| macOS Intel or Apple silicon | Choose the matching x64 or arm64 archive. Run `./CrossPlatformCloudSync` from the extracted directory. |

If necessary, use `chmod +x CrossPlatformCloudSync` in the extracted directory on Unix. Verify the source of unsigned software before using it. Follow [Google Drive setup](google.md) to supply the desktop client. A source build can also copy a local configuration from the solution root.

Opening the app again brings the existing window forward. If you see **This profile is already in use**, choose **Quit** from the other copy’s tray menu. Check for an older CloudSync installation or another signed-in desktop session. Reopen the app under your usual account. Keep the profile and its lock file in place.

## First sync

1. Back up the originals independently. Close any editor that writes to the folder. Start with a disposable folder and a sample text file.
2. Choose **Connect Google Drive**. Give each device a distinct name in **Settings**.
3. On the first device select **Add folder**. Verify the included files, exclusions and size. A folder needs at least one file for the first upload. If another folder shares its name, check the ID before linking.
4. Wait for **Synced**. On the second device sign in to the same account and choose **Folders → Cloud only → Choose folder**. Use an empty directory to receive the cloud version. Paths can differ between devices.
5. Edit the sample on the second device. Close the editor and wait until both devices show **Synced**. Verify the first device received the change. Use **Sync all** for an immediate check.

Avoid system directories, nested sync roots, symlinks and folders already controlled by another sync client. The app copies relative names and file contents. Empty directories and access permissions do not travel with a version. The app does not add end-to-end encryption.

## Everyday use

- Under **Folder options → Sync protection**, enter the actual editor process name to defer transfers while the process is visible. If detection is unreliable, pause the folder manually. Automatic replacement can overwrite open files.
- In **File exclusions**, enter one case-sensitive pattern per line. Use `*.tmp` for matching filenames or `cache/**` for a subtree. Preview the changes. Check new rules on your other devices as well.
- With **Compare versions**, examine both sides and export each copy to its own empty directory. **Decide later** pauses the folder. Choosing a version resolves the conflicting branches. The newest timestamp alone cannot choose a winner.
- **Activity** lists recent uploads. **Version history** shows up to five recent available copies. Use **View all versions** for older entries. Restoring creates a new version.
- **Manage storage** moves selected eligible archives to Drive trash after confirmation. Manifests remain. The last five available versions per branch and shared conflict history are protected.
- **Unlink folder** stops sync and leaves existing copies in place. **Local backups** is available even when signed out.

## Steam Deck in Desktop Mode

1. In Dolphin, extract the Linux x64 tar.gz inside Home. Keep the executable with its supporting files. Put `oauth.json` beside the executable.
2. Open **Properties → Permissions** to confirm the launcher is executable. Use the system browser for sign-in.
3. Select a real directory in a writable location. Press Ctrl+H in Dolphin to show hidden files.
4. Use the touchscreen, trackpad or Steam Input mappings. Tab and arrow keys move focus. Enter activates, Escape dismisses, Ctrl+F searches and F5 checks all folders.

The sidebar collapses on narrow displays. Small Linux desktops start maximized. Keep the desktop session open. Gaming Mode, session switching and physical Steam Deck input still need hardware testing.

Linux needs a glibc-based system, X11 or XWayland, fontconfig, ICU, OpenSSL, D-Bus, a browser and a working folder picker. Persistent login uses Secret Service. See [Avalonia Linux deployment](https://docs.avaloniaui.net/docs/deployment/linux).

## Updating and recovering

Quit older versions before opening a new build. Existing profiles and Drive folders are reused in place. If the startup entry still launches an older executable, turn **Launch at sign-in** off and back on in Settings. Each device keeps its own database and sign-in keys.

After an interruption, close editors, reconnect the drive and restart the app. It can finish a known partial replacement or roll it back. If a file has changed unexpectedly, preserve the current files and review the difference. Open **More options → Diagnostics** to locate the profile. Keep the database, backups and staging folders intact.

For manual recovery, download a matching ZIP and JSON pair from Drive. Check the archive SHA-256 against `archiveSha256`. Inspect paths before extracting to a new empty directory. Check each file against the manifest before copying it back. Retain the previous files until you have verified the result.
