# Security and data safety

## Report a problem privately

Use **Security → Report a vulnerability** on the GitHub repository when private reporting is enabled. If the option is unavailable, request a private contact route from the maintainer without describing the vulnerability publicly. Never post confidential details, account identifiers, private paths or file contents in a public issue.

Include the version, platform, expected behavior and a minimal reproduction with invented filenames and data. If data may have been overwritten, pause sync on every device, preserve local files and follow the [recovery guide](docs/recovery.md).

## Scope

The current preview is under development. There are no supported stable releases yet. The [release checklist](docs/release.md) tracks known blockers.

- The system browser handles Google sign-in. The app uses PKCE, a loopback redirect and the `drive.file` scope.
- The app stores full archives and manifests in the user's Drive. These contain filenames and file contents. There is no application-level end-to-end encryption.
- Sign-in keys use the operating system's credential protection, or the user can accept a temporary session. ZIP archives, local backups and the SQLite profile need separate filesystem protection.
- Never share `oauth.json`, client secrets, authorization codes, tokens, DPAPI files, profile databases or diagnostic dumps. Revoke access through Google if a token may have leaked.
- Local build and publish directories can contain the owner's OAuth configuration. Only separately verified packages from `artifacts/release` are candidates for distribution.

For the permission model, see [Google's Drive scopes](https://developers.google.com/workspace/drive/api/guides/api-specific-auth) and [OAuth for desktop applications](https://developers.google.com/identity/protocols/oauth2/native-app).
