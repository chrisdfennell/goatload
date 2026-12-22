# Goatload in Firefox

Firefox only runs add-ons that Mozilla has signed. Goatload is listed on addons.mozilla.org (AMO), so Mozilla
signs it, Firefox installs it from its page, and Firefox keeps it up to date by itself:
<https://addons.mozilla.org/en-US/firefox/addon/goatload/>. The installer offers that page on its last screen
(see "The installer" below); it no longer ships an `.xpi` file.

The account (step 2) is made once; each new version repeats steps 1 and 3.

## 1. Build the package

```powershell
pwsh scripts/pack-extension.ps1
```

This writes `artifacts\goatload-firefox-<version>.zip` (and the Edge/Chrome zip next to it). The version
comes from `Directory.Build.props`. AMO accepts each version number only once, so a new upload needs a
higher version there (and in `extension\manifest.json`, which the script checks matches).

## 2. Make a Mozilla account

1. Open <https://addons.mozilla.org/developers/> and click **Register** (top right).
2. Make the Mozilla account with your email and a password, then click the link in the confirmation email.
3. The first time you open the Developer Hub, AMO asks for a display name and for you to accept the
   **Firefox Add-on Distribution Agreement**. If it asks you to turn on two-step authentication, set it up
   with your authenticator app.

## 3. Upload it

1. In the Developer Hub open **My Add-ons** → Goatload → **Upload New Version** (for the very first upload it
   was **Submit a New Add-on**, with **On this site** picked so Goatload is listed on AMO).
2. Keep it **On this site**. "On your own" would make a signed file that isn't on AMO and doesn't update itself.
3. **Select a file**: `artifacts\goatload-firefox-<version>.zip`. The validator runs and should show
   **0 errors** and **1 warning**: "`downloads.setUiOptions` is not supported". That's expected. Goatload
   calls it only where it exists (Edge and Chrome), and Firefox skips it. Continue.
4. Platforms: tick **Firefox** only (not Android; Goatload needs the app on a Windows PC).
5. "Do you need to submit source code?": **No**. Nothing in the package is minified or generated; the
   files are the source.
6. If there's a box for notes to the reviewer, paste:

   > Goatload is a download manager app for Windows. This add-on hands downloads and video on the page to
   > the Goatload app on the same PC over native messaging (`com.goatload.host`). Nothing is sent to any
   > server. `<all_urls>`, `webRequest` and `cookies` are there so a download Goatload takes over gets the
   > same cookies and headers the browser would have used, and so video streams on a page can be spotted.
   > The data declared in `data_collection_permissions` goes only to that local app.

7. **Continue**. The "Version Signature Pending" page appears. Click **Go to My Submissions**.

## 4. What reviewers may ask

Listed add-ons go through AMO's review before the new version goes live; Mozilla can also review one by hand
later and email you. The likely questions:

- **Why `<all_urls>` and cookies?** Use the note above. Goatload has to download with the cookies the site
  set, or logged-in downloads fail.
- **Where does the data go?** Only to the Goatload app on the same PC. The add-on has no server, no
  analytics and no remote code.
- **The native app:** they may ask what `com.goatload.host` is or how to test it. Tell them it's the
  Goatload desktop app, and that the add-on falls back to Firefox's own download when the app isn't
  installed.
- **Data collection:** the manifest declares *browsing activity*, *website activity* and *website content*
  as required. Mozilla's policy counts data sent to a native app as "transmitted", so `"none"` would be
  wrong. Firefox lists these three in the "Add Goatload?" prompt.

If they ask for a change, fix it, raise the version, and upload again from step 1.

## 5. The installer

`installer\store-pages.json` holds the AMO address. When Firefox is installed (Setup looks it up under the
`App Paths\firefox.exe` registry key), the installer's last page shows a **Get Goatload for Firefox** checkbox.
Ticked, it opens the AMO page in Firefox, not in the default browser; there you click **Add to Firefox**, and
Firefox asks **Add Goatload?** and lists the permissions and data. Click **Add**. The box is ticked on a first
install and unticked on an upgrade, and a silent install never opens it. Setup still registers the native host
for Firefox (from `ids.json`) every time.

Firefox stopped installing add-ons silently from the registry in version 74, so that click in Firefox is the
only manual step.

If the AMO address ever changes (a new slug), change it in `installer\store-pages.json` (the installer's only copy)
and in the README's store table, and build the installer again.

## Updates

AMO updates the add-on in every Firefox that has it. For a new version: raise the version, repeat steps 1 and
3, and wait for the review. The add-on ID (`goatload@goatload.app`) never changes.
