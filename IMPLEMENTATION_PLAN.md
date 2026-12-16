# Implementation plan

## 1. Core and file safety

- [x] Model immutable folder versions, shared bases, local bindings and a version graph.
- [x] Validate portable paths, SHA-256 hashes, file counts, sizes and exclusion patterns.
- [x] Test both sides of sync decisions, history retention and multi-head conflict handling.

## 2. Storage and recovery

- [x] Use a per-device SQLite profile with account-scoped state and atomic journal transitions.
- [x] Stage full archives, validate before replacement and preserve a verified backup.
- [x] Recheck both the remote heads and local tree before publication or replacement.
- [x] Preserve unexpected edits and interrupted writes during recovery.

## 3. Account and background sync

- [x] Implement Google Desktop OAuth, PKCE, loopback return, refresh, revocation and OS credential storage.
- [x] Handle HTTP retries, interrupted uploads, stale cloud listings, offline work and process protection.
- [x] Keep local OAuth configuration out of test output, shared packages and Git.

## 4. Desktop and documentation

- [x] Use the Cross Platform Cloud Sync name in the desktop UI, application metadata, solution, packages and guides.
- [x] Preserve existing profiles, credential service names, v1 wire keys and Drive metadata.
- [x] Support keyboard navigation, compact layouts, process rules, comparison, export, history and recovery.
- [x] Capture synthetic desktop and compact views for the English README.
- [x] Add a looping welcome preview and a static fallback for readers who prefer reduced motion.
- [x] Animate the lakeside scene, verify the loop, and stop redraws when the window is hidden.

## 5. Maintainability

- [x] Group production projects under src and test projects under tests.
- [x] Separate the HTTP retry policy, manifest codec, catalog service and publication checks.
- [x] Separate desktop composition, workspace reads, connection setup, resources and dialog responsibilities.
- [x] Constrain database table identifiers and save related preferences in one transaction.
- [x] Exercise legacy profile selection, v1 serialization and startup registration failures.
- [x] Handle denied activation, timeouts and simultaneous shutdown without bypassing the exclusive profile lock.

## 6. Preview verification

- [x] Run a locked Release build, automated Windows tests and coverage. See [verification results](docs/progress.md).
- [x] Keep a 100% line and branch target for the application. Reach complete coverage for Core.
- [x] Configure a three-OS CI matrix, isolated source checks and separate binary archives with checksums.
- [x] Verify all four target builds and launch the extracted Windows package with synthetic data.
- [x] Prepare the contribution guide, security policy, issue forms, PR template, license draft, changelog and release notes template.
- [ ] Run CI on the hosted platforms and complete the [manual matrix](docs/manual.md).
- [ ] Reach full application line and branch coverage. Current gaps remain visible in the report.
- [x] Update the native SQLite package and assert the loaded engine version.
- [ ] Audit release dependencies online.
- [x] Include MIT with Commons Clause v1.0 and third-party notices.
- [x] Check working files, staged blobs, Git history and release archives with local redacted checks.
- [ ] Check signing, notarization and physical devices before a stable release.
- [ ] Validate the installed preview with two devices and real Google Drive.
