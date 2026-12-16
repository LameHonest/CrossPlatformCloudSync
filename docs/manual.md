# Manual verification

Use disposable folders and a dedicated Google test account. Keep an independent copy of every test file. Do not use a production profile for fault injection.

## Device matrix

| Device | Check |
| --- | --- |
| Windows x64 | Start the extracted EXE, sign in, restart, verify DPAPI persistence, startup preference, tray and second-launch activation. |
| Linux x64 | Check X11 or XWayland, the system folder picker, Secret Service, browser callback and Unix permissions. |
| Steam Deck Desktop Mode | Check 1280×800 and scaled layouts, scrolling, touch input, Steam Input mappings, browser return, suspend and resume. |
| macOS Intel and Apple silicon | Verify the matching launcher, OS security prompts, Keychain, folder picker, file replacements and startup preference on each architecture. |

## Two-device exchange

1. Use the same desktop client and Google account. Give each device a distinct name. Choose two unrelated local paths.
2. Add a small nested folder on the first device. Include a Unicode filename, an empty file and a file excluded by a pattern. Wait for **Synced**.
3. On the second device choose an empty directory and compare the included files byte for byte. Edit a document, close the editor and wait for the first device to receive it.
4. Pause both devices. Edit the same file differently on each. Resume one device first and wait for its upload. Resume the other. Both copies must remain available for review.
5. Export both versions into separate empty directories. Choose **Decide later** and verify the pause survives a restart. Resume, choose one copy and confirm. Verify the selected contents and the backup of the replaced files.
6. Disconnect the network, edit a file and restart. Reconnect and verify queued changes. Disconnect a removable drive and confirm no remote deletion is inferred.
7. Change exclusions on one device. Preview the file list on the other before accepting. Confirm excluded content stays local.
8. Create more than five revisions. Restore an older version and verify the new head. Check that storage cleanup offers only eligible archives and respects cancellation.
9. Unlink a folder, then sign out. Confirm both copies remain. Test revocation only on the disposable account and verify the other device's response.

## Recovery and upgrade

Use the [recovery guide](recovery.md). Test an earlier disposable profile with a saved account, paused binding and pending operation. The new build must select the same profile, credential namespace and remote folder. Confirm the application cannot expose a different account's folder list.

Record the app and runtime versions, OS build, scaling, result and any skipped checks. Redact paths, account data and secrets before sharing findings.
