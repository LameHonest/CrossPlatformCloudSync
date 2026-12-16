# Changelog

## 0.1.0-preview.1

### Added

- Two-way folder sync using Google Drive, file exclusions, version history and local backups.
- Conflict comparison, export of either version, pause and recovery after interrupted replacements.
- A seamless lakeside animation on the welcome screen and in the empty library.
- An English desktop interface with compact navigation and a Steam Deck Desktop Mode guide.
- Unit tests, HTTP simulations, on-disk recovery tests and Windows UI checks with line and branch reports.

### Changed

- Renamed the application and solution to Cross Platform Cloud Sync. Existing profiles, account key references and Drive folder IDs remain in use.
- Separated manifest handling, catalog validation, publication, HTTP retry policy and desktop state projection.
- Created separate destinations for local publish output and shareable archive candidates.

### Fixed

- Upgraded the native SQLite dependency to 3.53.3 and added a runtime regression test for CVE-2025-6965.
- When another desktop account holds the profile, a second launch now explains how to resume safely.
- A common version must match both its stored ID and tree hash.
- Losing the OAuth configuration between startup and sign-in now leads to a setup message.

See [release readiness](docs/release.md) for remaining checks.
