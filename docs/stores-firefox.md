# Goatload in Firefox

Firefox only runs add-ons that Mozilla has signed. Mozilla signs add-ons for free, including ones that are
never listed on addons.mozilla.org (AMO). Goatload goes up as **"On your own"**: Mozilla signs it, nobody can
find it on AMO, and the signed file is yours to ship in the installer.

You do this once per version. It takes about 15 minutes, plus waiting for Mozilla's signing email (usually
a few minutes).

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

## 3. Upload it as "On your own"

1. In the Developer Hub click **Submit a New Add-on** (or **Submit Your First Add-on**).
2. Pick **On your own**. Don't pick "On this site": that would put Goatload on AMO, in public.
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

Unlisted add-ons are usually signed automatically within minutes. Mozilla can still review one by hand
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

## 5. Download the signed file

1. When the "signed" email arrives, follow its link (or **My Add-ons** → Goatload).
2. Under the latest version click **View All**, then open the version you just uploaded.
3. Right-click the `.xpi` file link and choose **Save Link As...**.

## 6. Put it in the installer

Save it as `installer\firefox\goatload.xpi` in the repo (make the `firefox` folder if it isn't there) and
commit it, so every installer build ships it. Then build the installer as usual:

```powershell
pwsh scripts/build-installer.ps1
```

When `installer\firefox\goatload.xpi` exists, the installer:

- copies it to `<install folder>\firefox\goatload.xpi`;
- registers the native host for Firefox (it always does, from `ids.json`);
- shows an **Add Goatload to Firefox** checkbox on its last page (only when Firefox is installed). Ticked,
  it opens the file in Firefox, which asks **Add Goatload?** and lists the permissions and data. Click **Add**.

Firefox stopped installing add-ons silently from the registry in version 74, so that one click in Firefox
is the only manual step.

## Updates

The add-on has no update URL, so Firefox doesn't update it by itself. For a new version: raise the version,
repeat steps 1, 3, 5 and 6, and run the new installer with the checkbox ticked. Firefox replaces the old
version (same add-on ID, `goatload@goatload.app`).
