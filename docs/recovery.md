# Recover a folder safely

If the sync state looks wrong, pause the folder on every device. Close applications writing to it. Keep the folder itself, any local backups and the profile directory intact. Make independent copies before trying a repair.

## Conflicting edits

1. Select **Compare versions**. Review the file differences and the device behind each version.
2. Export the local and cloud copies to separate empty directories outside all sync roots. If there are several cloud heads, inspect each one.
3. Choose **Decide later** to leave the folder paused while you compare. If you need a manual merge, prepare it outside the sync roots first.
4. Choose the intended version only when you understand which files it will replace. Confirm the result on both devices before deleting any independent copy.

## Interrupted replacement

Reconnect any missing storage and close file editors. Restart the application. It examines the journal, backup and staged files. It may finish the replacement or roll back if the prepared version is unavailable. If it sees unexpected content, preserve the current files using the recovery prompt. The folder stays paused pending review.

An empty previously synced folder does not authorize a mass deletion. Do not create a new sync binding over an unverified directory.

## Profile and backup locations

Open **More options → Diagnostics** for the active profile. Use **Local backups** even when signed out. Each folder has its own ID under `backups`. A timestamp and random suffix identify each backup.

| System | Usual location for a new profile |
| --- | --- |
| Windows | `%LOCALAPPDATA%\CrossPlatformCloudSync` |
| Linux | `$XDG_DATA_HOME/CrossPlatformCloudSync` or `~/.local/share/CrossPlatformCloudSync` |
| macOS | `~/Library/Application Support/CrossPlatformCloudSync` |

An upgrade may keep the old `GameSync` or `CloudSync` directory. Do not rename it, move the SQLite database between devices or delete staging files. The profile includes `state.db`, `diagnostics.log`, `backups`, `inbox`, `outbox` and an instance lock. Windows also stores protected key files there.

## Manual extraction

Download the matching JSON and ZIP from Drive. Compare the ZIP SHA-256 with `archiveSha256` in the manifest. Review the paths and sizes. Extract only to a new, empty directory. Compare each file against its recorded SHA-256 and review the result before restoring anything. A matching hash checks integrity. It cannot establish the trustworthiness of an archive and manifest changed together.

Do not post any of these files publicly. See [security reporting](../SECURITY.md).
