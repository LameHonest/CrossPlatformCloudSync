# Testing and coverage

The suite uses xUnit and the Coverlet VSTest collector. The measured assemblies are CrossPlatformCloudSync.Core, CrossPlatformCloudSync.Infrastructure and the CrossPlatformCloudSync desktop executable. The application UI and platform adapters stay in scope.

## Run the suite

Install the .NET 10 SDK and PowerShell 7.4 or later. Run these commands from the repository root.

```sh
dotnet restore CrossPlatformCloudSync.slnx --locked-mode
dotnet build CrossPlatformCloudSync.slnx -c Release --no-restore
dotnet test tests/CrossPlatformCloudSync.Tests -c Release --no-build
```

For focused runs, add one filter.

```sh
dotnet test tests/CrossPlatformCloudSync.Tests -c Release --no-build --filter Category=Unit
dotnet test tests/CrossPlatformCloudSync.Tests -c Release --no-build --filter Category=Integration
dotnet test tests/CrossPlatformCloudSync.Tests -c Release --no-build --filter FullyQualifiedName~DesktopLayoutTests
```

The desktop test opens temporary Windows application windows. Allow them to close automatically. It uses a synthetic account, a private test directory and scripted selections. It does not use your actual profile or a live Google Drive account.

## Check coverage

Double-click `Run-Tests.cmd` on Windows or run `pwsh -File scripts/coverage.ps1`. The strict check exits with an error if either line or branch coverage falls short of 100%. The report remains available even after a coverage failure.

```powershell
pwsh -File scripts/coverage.ps1 -ReportOnly -OpenReport
```

Report-only mode still requires a successful build, passing tests, three measured assemblies, matching Coverlet and Cobertura totals, and complete line and branch coverage in Core. For an offline package cache, pass `-OfflineConfig` with the path of your local NuGet configuration. Offline restore cannot provide a current vulnerability audit.

| File in `artifacts/coverage` | Contents |
| --- | --- |
| `index.html` | Per-file coverage and missed source locations |
| `summary.json` | Counts, percentages, skipped cases and target result |
| `coverage.json` | Per-method line and branch points |
| `coverage.cobertura.xml` | Coverage in Cobertura format |
| `tests.trx` | Test outcomes and timings |

CI measures Windows, Ubuntu and macOS separately. The combined report adds hits only for identical source points. Incompatible branch maps fail the merge. The combined test counter counts executions across runners. The default workflow reports gaps on pushes and pull requests. Its manual run also enforces the whole-application threshold.

## What the tests verify

- Pure tests exercise conflict decisions, version ancestry, retention, hashes, exclusions, path validation and error classification.
- Integration tests use real temporary files, SQLite databases, ZIP archives and checksums. They interrupt publication and replacement at different steps and assert the content of both devices and backups.
- HTTP test handlers simulate Google responses. OAuth uses a real loopback callback with dummy credentials. The suite exercises retries, stale listings, corrupted data, authorization failures and account isolation.
- Compatibility tests cover the earlier profile names, credential namespaces, SQLite references and v1 manifest keys.
- Windows tests exercise layout and keyboard navigation, sign-in cancellation, folders, history, recovery, conflicts and cleanup. In an isolated local profile the DPAPI test can verify a safe failure if protection is unavailable. CI requires a successful round trip.
- Unix tests cover sockets and read/write permissions. A skipped test is reported separately. Real Google Drive, OS integration and physical devices require [manual testing](manual.md).

See [Microsoft's testing guidance](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices), [xUnit lifecycle guidance](https://xunit.net/docs/shared-context) and [Coverlet's VSTest instructions](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/VSTestIntegration.md). Coverage records execution. The assertions on preserved data and rejected writes are equally important.
