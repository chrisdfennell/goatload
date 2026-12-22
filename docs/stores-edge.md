# Goatload on Microsoft Edge Add-ons

Why: Edge nags at every start about an unpacked extension in Developer mode. A Hidden listing on Edge Add-ons stops that. It's free, it isn't searchable, and it installs only from its link.

Nothing here is done for you. You create the account, upload the zip and press Publish yourself.

## 1. Register (free, once)

1. Sign in at Partner Center's Edge program, `https://partner.microsoft.com/dashboard/microsoftedge/public/login`, with a personal Microsoft account (Outlook/Live/Hotmail) or GitHub. Work or school accounts aren't accepted.
2. The "Microsoft Edge Developer Account Registration" form opens. If it doesn't: Account settings > Programs > Microsoft Edge > Get started.
3. Country/region: United States. This can't be changed later.
4. Account type: **Individual**. Verification is quicker, and this can't be changed later either.
5. Publisher display name: the name shown on the listing, up to 50 characters. It must be free to use (for example "N3A Studios" or your own name).
6. Contact info, accept the App Developer Agreement, then Finish. There's no fee. A confirmation mail arrives when the account is verified, and you can carry on with step 2 while you wait.

## 2. Build the zip

```
pwsh scripts/pack-extension.ps1
```

This writes `artifacts\goatload-edge-<version>.zip`, the Chromium package for both Edge and Chrome. It drops the dev `key`, the tests, the scripts and `ids.json`, and it fails if the versions in `manifest.json` and `Directory.Build.props` differ. Upload that file as it is. Don't upload a zip of the `extension` folder: that one still has the `key` and the tests.

## 3. Create the listing

In Partner Center, choose **Create new extension** and drop the zip on "Upload package". Then fill in each page:

- **Availability**
  - Visibility: **Hidden**.
  - Markets: leave all markets.
- **Properties**
  - Category: Productivity.
  - Website and Support contact: optional. Leave them empty, or use the privacy page's address.
  - Mature content: off.
- **Privacy**
  - Single purpose: "Hands the browser's downloads and the video on the current page to the Goatload download manager installed on the same PC."
  - Permission justification: one box per permission. Paste the lines from `store/edge-listing.md` under "Permissions: why each one". Use the `host access` line for host permissions / `<all_urls>`.
  - Remote code: **No, I am not using remote code**.
  - Data usage: nothing reaches you or any server. Data goes only to the app on the same PC, over native messaging. So tick no data types, then tick the three certification boxes. If a reviewer asks, the privacy policy explains the hand-off to the local app.
  - Privacy policy URL: required, because the extension reads cookies. Use the privacy page on goatload.win (`https://goatload.win/privacy/`, the one the README links), kept in step with `store/privacy.md`. Don't add the address to `store/`: `listing.test.js` keeps that folder free of URLs.
- **Store listings** > English > Edit details
  - Name and short description: these come from the manifest and can't be edited here.
  - Description: paste the "Description" section of `store/edge-listing.md`. It's over the 250-character minimum.
  - Extension logo (required): `store-logo-300.png`, written by `Goatload.exe --export-art <folder>`.
  - Screenshots (optional): 1280x800. Ideas are listed in `store/edge-listing.md`. Leave out any site you wouldn't want named.
  - Search terms: none. The listing is Hidden.
- **Publish** > Notes for certification: "The extension needs the Goatload desktop app (a Windows download manager) on the same PC, which it reaches through native messaging (host com.goatload.host). Without the app it changes nothing: downloads stay in the browser. To see it work without the app: right-click a link to see 'Download with Goatload'; open a page with a `<video>` element and the toolbar badge counts it, and the popup lists it."

Certification takes up to 7 business days. When it passes, the status changes to "In the Store".

## 4. Put the store ID into Goatload

1. On the extension's **Extension overview** page in Partner Center, copy the **CRX ID**: 32 letters, a to p. It exists once the package is uploaded and never changes. The overview also shows the listing URL, which is the Hidden link.
2. Set it in `extension/ids.json`:
   ```json
   { "unpacked": "ffghlcncmnfmonecoogkmehoinckmofk", "edgeStore": "<CRX ID>", "chromeStore": "dmgmkklggnbfeldbmjiaanibpmolnidm", "firefox": "goatload@goatload.app" }
   ```
   Keep `unpacked`: Chrome and dev builds still use it. A test checks that the value is a valid Chromium ID.
3. Build and run the installer (`pwsh scripts/build-installer.ps1`, then run `Goatload-Setup-<version>.exe`). It does three things:
   - It allows the store ID in the native host manifest, so the store copy can reach Goatload.
   - It writes `HKCU\Software\Microsoft\Edge\Extensions\<CRX ID>` with `update_url` = `https://edge.microsoft.com/extensionwebstorebase/v1/crx`. Edge then offers the store extension and asks you to turn it on, by its next start at the latest.

   - It shows **Get Goatload for Edge** on its last page (when Edge is installed). Ticked, it opens the listing in Edge, where you choose **Get**.

   That ID is the one step: `scripts/store-pages.ps1` (run by `build-installer.ps1`) leaves the Edge checkbox out while `edgeStore` is `null` and adds it once it's set, with the address `https://microsoftedge.microsoft.com/addons/detail/goatload/<CRX ID>` from `installer/store-pages.json`. If the listing URL Partner Center shows has a different form, change it there; nothing else needs touching.

   Uninstalling Goatload removes that registry entry. If Edge installed the extension from that entry, Edge removes it too. A copy you got from the listing link stays until you remove it yourself.

## 5. Swap the unpacked copy for the store one

1. Turn on the store copy, from Edge's "new extension added" prompt, the installer's **Get Goatload for Edge** box, or the Hidden listing link (choose Get).
2. In `edge://extensions`, **Remove** the unpacked Goatload (the one loaded from `%LOCALAPPDATA%\Programs\Goatload\extension`, ID `ffgh…mofk`). While both are on, both catch every download: two catch boxes, two context menu entries, two badges.
3. Turn **Developer mode** off if nothing else needs it. That's what stops the start-up warning.
4. Check that a download over 1 MB opens the catch box once, and that the badge counts a video.

The installer still copies the unpacked folder into `%LOCALAPPDATA%\Programs\Goatload\extension` for Chrome. Leaving it on disk does nothing in Edge.

## Updates

1. Bump the version in `Directory.Build.props` and `manifest.json`, then run `pack-extension.ps1` again.
2. In Partner Center, open the extension > Packages, upload the new zip, then Publish.
3. Each update goes through certification again. Edge updates the installed copy on its own.

The store ID stays the same, so `ids.json` doesn't change.
