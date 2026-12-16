# Architecture

Cross Platform Cloud Sync is a single-user desktop process. One process owns a profile at a time. A second invocation requests activation through a local pipe. The app needs no background system service.

| Project | Responsibility |
| --- | --- |
| `src/CrossPlatformCloudSync.Core` | Content hashes, portable paths, exclusions, version graph, retention and deterministic sync decisions |
| `src/CrossPlatformCloudSync.Infrastructure` | SQLite, safe file access, archive checks, Google Drive, OAuth, credential storage, publication, recovery and scheduling |
| `src/CrossPlatformCloudSync.Desktop` | Application startup, Avalonia windows, settings, workspace projection and OS integration |
| `tests/CrossPlatformCloudSync.Tests` | Isolated unit and integration tests, synthetic Google responses and Windows desktop workflows |

## From an edit to a confirmed version

1. `SyncAgent` collects changes, waits for the quiet interval, checks process protection and schedules work. A serialized queue in `MainViewModel` coordinates background and interactive work.
2. `CatalogService` reads the remote inventory through `IVersionStore`. It verifies manifest identities, checksums and cache consistency. `ManifestCodec` provides a single JSON encoding for publication and recovery.
3. `SyncEngine` inspects the local tree. `Decision.Compare` combines its digest, the saved common version and the current graph heads. Independent edits, missing history, empty trees and changed exclusions require explicit handling.
4. Publication stages immutable copies. The engine records the pending operation in SQLite, uploads the archive, checks the heads and local state again, then publishes its manifest. A later lookup verifies both objects before committing the new base.
5. Before applying a version, the engine checks the archive, local state and version graph again. It verifies a backup and records the intended replacements. A restart uses that journal to finish or reverse a recognized intermediate state. Unexpected edits block the operation.

## Boundaries

- `GoogleDriveStore` implements `IVersionStore`. `DriveTransport` owns HTTP request retries and credential refresh. The filesystem store supports repeatable two-device tests.
- `ICredentialVault` keeps secret storage separate from the OAuth flow. `DriveConnection` creates authenticated clients. The application composition root owns the HTTP client and passes dependencies to the main model.
- `WorkspaceReader` projects stored versions, local bindings and agent status into screen data. The UI can display one representative version per row. All conflict decisions still use the full graph.
- `ProfileDatabase` accepts a closed set of table identifiers. Device settings and preferences are stored together in one SQLite transaction. Profile migrations do not run merely because the product name changed.

## Compatibility

New profiles use `CrossPlatformCloudSync`. Existing `GameSync` and `CloudSync` profiles are reused in the same lookup order as before. Existing key namespaces, the activation pipe prefix, legacy SQLite column names, v1 JSON properties and Drive application tags are deliberate compatibility identifiers. Renaming these without a migration could strand existing backups or create a second remote history.

The local display name can change independently of the Google OAuth consent screen. Change Google branding in the same Google Cloud project if needed.
