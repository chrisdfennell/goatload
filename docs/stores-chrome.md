# Goatload in the Chrome Web Store

How to put the Goatload extension in the Chrome Web Store as an unlisted item, so Chrome installs and updates it
from the store instead of the unpacked folder. All of it is done by hand; no script uploads anything.

Until then Chrome runs the unpacked copy: `chrome://extensions` → Developer mode on → **Load unpacked** →
`%LOCALAPPDATA%\Programs\Goatload\extension`. Its ID is pinned (`ffghlcncmnfmonecoogkmehoinckmofk`), and the host
already allows it. (Chrome 137 and later ignore the `--load-extension` switch, so the button is the only way.)

## 1. Developer account (once, $5)

1. Pick the Google account that will own the item. Its email can't be changed later, and it gets the review and
   take-down mail, so use one you read.
2. Open the developer dashboard: <https://chrome.google.com/webstore/devconsole>. The first visit shows the
   registration page.
3. Accept the developer agreement and policies, and pay the one-time $5 registration fee.
4. In **Account**: set the publisher name (shown as "Offered by"), and verify the contact email (required). If it
   asks whether you're a trader, Goatload is a free personal tool: non-trader.

## 2. Build the package

```
pwsh scripts/pack-extension.ps1
```

Upload `artifacts\goatload-chrome-<version>.zip`. It has no `key` (the store refuses a new item that has one and
gives the item its own ID), no tests or scripts, and the script checks the store limits (description up to 132
characters, plain version number, no `update_url`). Use pwsh 7: Windows PowerShell 5.1 writes zip paths the store
can't read, and the script stops if it sees them.

## 3. New item

Dashboard → **New item** → choose the zip. Then fill each tab from `store/chrome-listing.md`:

- **Store listing**: description, category Tools, language English, the 128x128 icon, at least one 1280x800
  screenshot (ordinary software downloads only; no video sites in a screenshot).
- **Privacy practices**:
  - Single purpose: the sentence under "Single purpose".
  - Permission justifications: one box per permission. The ones reviewers look at hardest:
    - `nativeMessaging`: the only channel to the Goatload app on this PC; nothing else is reachable that way.
    - `downloads`: sees each download the browser starts, hands it to Goatload, cancels the browser's own copy.
    - `webRequest`: reads response headers to notice HLS, DASH and video responses; never blocks or changes a
      request.
    - `cookies`: the site's cookies go to the local app only, so signed-in downloads work.
    - Host permission (`<all_urls>`): downloads and videos can come from any site.
    The rest (`downloads.ui`, `contextMenus`, `storage`) are in the listing file too.
  - Remote code: **No**.
  - Data usage: tick Web history, Authentication information and Website content (the store wants local-only
    handling disclosed too), and the three certifications.
  - Privacy policy: the store wants an address: `https://goatload.win/privacy/`, kept in step with
    `store/privacy.md`.
- **Distribution**: free, all regions, visibility **Unlisted**. Not Public (nobody else needs to find it), not
  Private (a private item is served only to signed-in testers, so the installer's entry couldn't fetch it).

**Submit for review.** With `<all_urls>`, `cookies` and `webRequest` expect the longer review (days, sometimes
more). If it's approved with "publish manually" picked, publish within 30 days or it goes back to draft.

## 4. Put the store ID in Goatload

1. Copy the item ID: 32 letters `a`–`p`, shown on the item's dashboard page and at the end of its store address.
2. In `extension/ids.json` set `"chromeStore": "<that id>"`. `node --test` (in `extension\`) checks it's a valid
   Chromium ID.
3. Build and run the installer (`pwsh scripts/build-installer.ps1`, then `artifacts\Goatload-Setup-<version>.exe`).
   Setup then
   - lets the store ID use the native host (next to the unpacked ID), and
   - writes `HKCU\Software\Google\Chrome\Extensions\<id>` with the store's update address.
   - shows **Get Goatload for Chrome** on its last page (when Chrome is installed): ticked, it opens the store page
     in Chrome. The address is in `installer/store-pages.json`, built from this ID.
4. Start Chrome. It says a new extension was added; turn it on (or choose **Add to Chrome** on the store page).
5. Remove the unpacked Goatload from `chrome://extensions`. Two copies would both catch every download.

## Updates

Raise the version (`Directory.Build.props` and `extension/manifest.json` together; the pack script refuses a
mismatch), run the pack script, and on the item's **Package** tab upload the new `goatload-chrome-<version>.zip`.
Chrome picks the update up by itself after review.
