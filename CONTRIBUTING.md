# Contributing

Start with the [architecture](docs/architecture.md) and [test instructions](docs/testing.md). Review the [license and attribution terms](docs/licensing.md). Coordinate with the maintainer before submitting code or artwork.

## Development setup

1. Install .NET 10 and PowerShell 7.4 or later.
2. Restore the locked solution and build Release using the [README](README.md#build-from-source).
3. Reproduce the issue with temporary folders and synthetic content. Keep any private OAuth configuration local.
4. Add a regression test that demonstrates the behavior. Keep a change focused on a single concern.

## Code review

- Keep sync decisions deterministic and independent of the UI, database and network. Prefer a direct function over an abstraction that has no separate responsibility.
- Put filesystem and remote operations behind the existing boundaries. Avoid blocking the Avalonia UI thread. Preserve serialization of foreground and background operations.
- Treat folder IDs, manifest property names, Drive metadata, SQLite keys and recovery journals as compatibility contracts.
- Never silently choose one side of a conflict. Verify the current local tree and cloud heads before replacing files. Preserve the recovery path and the user's ability to export both sides.
- Keep strings in the English resource file. Check small and desktop layouts after changes. Use synthetic screenshots only.
- Run `dotnet format whitespace CrossPlatformCloudSync.slnx --verify-no-changes --no-restore`, the relevant tests and the full suite. Report the actual coverage and any skipped platforms.

## Sharing a report

Describe the OS, app version, expected result and a minimal reproduction. Remove identifiers, personal paths and account details. Never attach a profile directory, credentials, a database, archives, logs or raw test output to a public issue. Use [private reporting](SECURITY.md) for security issues or possible data exposure.
