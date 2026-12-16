# Preview verification record

## 0.1.0-preview.1 · Windows · 2026-12-16

The locked offline Release build succeeded. The full run discovered 210 tests. **208 passed, 2 were skipped and none failed.** The skipped tests require Unix file permissions and a Unix-domain socket. The strict coverage command returned exit code 1 because the overall line and branch target remains unmet.

| Assembly | Lines hit | Line coverage | Branches hit | Branch coverage |
| --- | ---: | ---: | ---: | ---: |
| Core | 138 / 138 | 100% | 188 / 188 | 100% |
| Infrastructure | 1,152 / 1,212 | 95.05% | 945 / 1,057 | 89.40% |
| Desktop | 1,806 / 1,878 | 96.17% | 1,236 / 1,458 | 84.77% |
| **Whole application** | **3,096 / 3,228** | **95.91%** | **2,369 / 2,703** | **87.64%** |

The sync decision module, catalog service, manifest codec, publication checks, sync operations, Drive transport and Google Drive store reached 100% of measured lines and branches. The report includes the entire desktop and infrastructure assemblies. See [testing](testing.md) for instructions to reproduce the measurement.

## What ran

- Synthetic sign-in with a local OAuth callback and HTTP simulations, separate SQLite profiles, archive integrity checks, multi-device conflicts and interrupted operations.
- Compatibility tests for legacy database locations, credential namespaces, v1 manifest fields and filesystem metadata.
- Exclusive profile locking with a real same-user pipe and simulated access denial, timeouts, disconnects and shutdown during activation.
- Frame comparisons for moving clouds, steam and water, fixed scenery, repeatability and seamless playback. Desktop tests check that the timer stops when hidden or detached.
- An isolated Windows desktop session with keyboard, settings, history, conflict, cleanup and recovery checks.
- In a separate Windows test build with only the profile root redirected, a locked profile without a listener showed a notice before database creation. Two ordinary launches left one responsive window. Closing that window released the profile lock.
- Self-contained cross-publishes for Windows x64, Linux x64, macOS x64 and macOS arm64. The offline cache supplied .NET 10.0.16 for Windows and 10.0.9 for the other targets.
- Verification of four ZIPs, the Linux tar.gz, SHA-256 checksums, required files and executable permissions. The Windows EXE from the archive completed the smoke run without a personal OAuth file.

## Still open

See [GitHub Actions](https://github.com/LameHonest/CrossPlatformCloudSync/actions) for hosted results. Real Drive exchange between devices, physical Steam Deck controls, Linux and macOS integration, and native credential round trips on a normal user profile require further checks. The local sandbox exercises the DPAPI failure path.

The native SQLite library was upgraded to 3.53.3 to address [CVE-2025-6965](https://github.com/advisories/GHSA-2m69-gcr7-jv3q). A regression test checks the loaded SQLite engine. The offline run cannot check the live vulnerability database. See the [release checklist](release.md) for the remaining decisions and checks.
