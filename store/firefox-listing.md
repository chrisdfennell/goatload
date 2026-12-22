# Firefox Add-ons (AMO) listing

Fields for the AMO Developer Hub. Nothing here is submitted automatically. Full walkthrough: `docs/stores-firefox.md`.

## Where

- Distribution: **On your own** (unlisted: Mozilla signs it, nobody can find it on AMO). Not "On this site".
- Upload: `artifacts/goatload-firefox-<version>.zip` (made by `scripts/pack-extension.ps1`).
- Platforms: **Firefox** only (not Android).
- Source code needed: **No** (nothing is minified or generated).

The validator should show 0 errors and 1 warning: "`downloads.setUiOptions` is not supported". Expected: Goatload only calls it where it exists.

## Notes to reviewer

Goatload is a download manager app for Windows. This add-on hands downloads and video on the page to the Goatload app on the same PC over native messaging (`com.goatload.host`). Nothing is sent to any server. `<all_urls>`, `webRequest` and `cookies` are there so a download Goatload takes over gets the same cookies and headers the browser would have used, and so video streams on a page can be spotted. The data declared in `data_collection_permissions` goes only to that local app. Without the app installed, the add-on falls back to Firefox's own download.

## If AMO asks for listing details

- Name: Goatload
- Summary: Hands your downloads and the videos you're watching to the Goatload download manager on this PC.
- Category: Download Management
- Homepage: the Goatload site (once it's up)
- Support: the Goatload site's issues page
- Privacy policy: the site's `/privacy/` page
- License: All Rights Reserved

### Description

Goatload is a download manager for Windows. This add-on is its bridge to Firefox: it hands your downloads to the Goatload app on your PC and shows a button on videos it can grab.

- Segmented downloads: one file is fetched in several pieces at once, with pause, resume and a speed limit.
- Stream detection: finds HLS, DASH and direct video files on the page you're watching, and offers to download them.
- A catch box: a small window that shows each download the add-on caught and lets you choose the folder before it starts.
- Alt+click: hold Alt while clicking a link and Firefox downloads it the normal way, skipping Goatload.

Requires the Goatload app, installed on the same PC. Without it the add-on does nothing.

## Data collection (already in the manifest)

Browsing activity, website activity and website content, as required. Mozilla counts data sent to a native app on the same PC as "transmitted", so "none" would be wrong. All of it goes only to the local Goatload app.

## After signing

Goatload is listed on AMO (https://addons.mozilla.org/en-US/firefox/addon/goatload/), and Mozilla updates it there. The installer doesn't ship the `.xpi`: its last page offers the listing (**Get Goatload for Firefox**).
