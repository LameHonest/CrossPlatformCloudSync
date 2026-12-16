# Connect Google Drive

Cross Platform Cloud Sync uses a Google OAuth desktop client. Public preview archives leave out the owner's configuration. You can use one desktop client across your devices. Keep the same Google Cloud project and account when upgrading to retain access to existing versions.

## Configure a desktop client

1. Open [Google Cloud Console](https://console.cloud.google.com/). Choose a project and enable **Google Drive API** in the API library.
2. In **Google Auth Platform**, configure **Branding** and **Audience**. Set the display name to **Cross Platform Cloud Sync** if you own the existing project. If your external app is in Testing, add the account you will sign in with to **Test users**.
3. In **Data Access**, add only `https://www.googleapis.com/auth/drive.file`. The [Drive scope reference](https://developers.google.com/workspace/drive/api/guides/api-specific-auth) describes how this limits access to files created by or explicitly shared with the app.
4. Under **Clients**, create a client of type **Desktop app**. Download its JSON file. A web application client is incompatible.
5. Rename the file to `oauth.json`. For a packaged app, put it next to the executable. For a source build, put it next to `CrossPlatformCloudSync.slnx` before building. Restart the app.

## Move an existing project from Testing to production

For the owner of an **External** OAuth project, publishing changes the audience for every OAuth client in that project. People outside the test list can authorize the app with their own accounts. This change does not share your Drive files or distribute the desktop app.

1. Open [Google Auth Platform](https://console.cloud.google.com/auth/overview). Select the project used by the installed desktop client. Under **Clients**, check for other clients that would be affected. Keep the existing desktop client and configuration.
2. Under **Data Access**, confirm that this app uses only `https://www.googleapis.com/auth/drive.file`. Check the app name, user support email and developer contact in **Branding**.
3. Open [Audience](https://console.cloud.google.com/auth/audience) and check **Publishing status**. If it says **Testing**, select **Publish app** and confirm. Reload the page and check for **In production**. If that status is already present, leave it in place.
4. Once pending sync operations finish, choose **Settings → Sign out**, then **Connect Google Drive**. Reconnect the same Google account on each device that used a test grant to get fresh authorization. Avoid the separate **Revoke Google access** action because it can disconnect other devices.
5. Restart the app and confirm that the existing folder list returns. If you need to check access outside the test list, use another account on a separate test device with disposable files.

Google documents [the test grant lifetime and audience rules](https://support.google.com/cloud/answer/15549945?hl=en). [Brand verification](https://developers.google.com/identity/protocols/oauth2/production-readiness/brand-verification) is a separate step for showing a custom name or logo on the public consent screen. Check **Verification Center** for project-specific requirements. Prepare a public homepage and privacy policy on a domain you control before submitting branding for review.

## Sign in

Select **Connect Google Drive** and complete the prompt in your system browser within three minutes. Check the account, app name and requested permission. Return to the app after the browser confirms the callback. Repeat on the second device.

The [desktop flow](https://developers.google.com/identity/protocols/oauth2/native-app) uses PKCE and a temporary loopback port. The app checks the returned state. It never asks you to paste a password, token or authorization code. Desktop clients cannot keep a bundled client secret confidential. Keep personal configurations out of public archives, issue reports and repositories.

## If the account disconnects

- If the configuration warning remains, check the filename, file location and client type. On Windows, enable visible file extensions to rule out `oauth.json.json`.
- If consent fails, check the test-user list and API settings. In external Testing mode the [refresh token can expire after seven days](https://developers.google.com/identity/protocols/oauth2#expiration).
- If your OS credential store is unavailable, the app offers a session-only sign-in. On Linux check that Secret Service is unlocked and `/usr/bin/secret-tool` is available.
- **Sign out** removes the local sign-in key. **Revoke Google access** can disconnect other devices too. Neither operation deletes versions on Drive.
