# Release process

The first release is **0.1.0-preview.1**. This is an unsigned preview. See [preview notes](preview.md), [Windows results](progress.md) and [hosted builds](https://github.com/LameHonest/CrossPlatformCloudSync/actions).

## Check the source

- Use a clean checkout and the locked NuGet graph. Run the private-data check before staging. Review the staged diff, binary assets, commit authors and history before the first push.
- Confirm [licensing](licensing.md), third-party notices, the changelog and package version. Review the security contact route in [SECURITY.md](../SECURITY.md).
- Run tests on Windows, Linux and macOS. Keep coverage gaps visible. The strict target is 100% for both lines and branches. Use the [manual matrix](manual.md) for device-specific checks.
- Check all direct and transitive dependencies against current advisories. SQLitePCLRaw.lib.e_sqlite3 3.53.3 replaces the version affected by [CVE-2025-6965](https://github.com/advisories/GHSA-2m69-gcr7-jv3q).

```powershell
pwsh -File scripts/verify-source.ps1
pwsh -File scripts/test-private-data.ps1
pwsh -File scripts/verify-git.ps1
dotnet restore CrossPlatformCloudSync.slnx --locked-mode
dotnet list CrossPlatformCloudSync.slnx package --vulnerable --include-transitive
pwsh -File scripts/coverage.ps1
```

The Git check requires a full checkout and at least one staged file or commit. It reads index blobs and objects reachable from local refs using Git and PowerShell. The test script writes synthetic examples to a disposable local repository. The scripts do not upload files or download security tools. Pattern matching cannot detect every credential, so review the selected files before pushing.

## Build and verify preview archives

Use PowerShell 7.4 or later. Work in a clean copy that contains no local OAuth configuration. Run the following commands from its root.

```powershell
pwsh -File scripts/publish.ps1
pwsh -File scripts/package.ps1
pwsh -File scripts/verify-packages.ps1
```

For an offline package cache pass `-OfflineConfig` to the publish script. Use `-CrossRuntimeVersion` only for an offline cross-build. Hosted builds use the SDK's runtime packs. An offline restore cannot provide a current dependency audit.

| Directory | Contents |
| --- | --- |
| `artifacts/CrossPlatformCloudSync/<rid>` | Local build with an optional private OAuth configuration. Never distribute this directory. |
| `artifacts/release` | Four ZIPs, Linux tar.gz and SHA256SUMS.txt. Review these after verification. |
| `artifacts/source` | Optional source export from `scripts/verify-source.ps1 -CreateArchive`. This includes untracked visible files. |
| `artifacts/coverage` | Reports and test output that can include local file paths. |

The package check validates the SHA-256 inventory, executable permissions, expected files, and archive contents. It looks for common secret formats and compares with the local OAuth configuration when available. Pass `-LocalConfig` to point to a private file outside a clean checkout. Review the actual archives as well.

## Publish a preview

Push the reviewed commit to `main` and check the platform matrix. For a preview, tag that commit with the matching version, for example `v0.1.0-preview.1`. The tag workflow checks the version, runs the matrix and builds the packages from a clean checkout. Only the release job can write a GitHub prerelease. Check all five downloads against the attached checksum inventory. Regular branch pushes and pull requests cannot publish a release.

Before promoting a stable version, finish real two-device Drive and Steam Deck tests, inspect permissions, review signing and notarization, and close the outstanding coverage gaps.
