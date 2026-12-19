# Chrome Web Store listing

Fields for the Chrome Web Store developer dashboard, tab by tab. Nothing here is submitted automatically.

## Package

- Upload: `artifacts/goatload-chrome-<version>.zip` (made by `scripts/pack-extension.ps1`; no `key`, the store gives the item its own ID).

## Store listing tab

- Name and summary: taken from the package (`Goatload`; "Hands your downloads to Goatload, the download manager on this PC.").
- Category: Tools
- Language: English
- Store icon: `icons/icon128.png` from the extension folder (128x128).
- Screenshots (1280x800): `artifacts/store-assets/chrome/screenshot-*.png`, made by `dev/Goatload.StoreArt`:
  1. The Goatload main window with a few ordinary software downloads in progress.
  2. The catch box over a browser window, showing an ordinary software download.
- Small promo tile (440x280) and marquee (1400x560): `artifacts/store-assets/chrome/promo-*.png`; optional for an unlisted item.

### Description

Goatload is a download manager for Windows. This extension is its bridge to the browser: it hands your downloads to the Goatload app on your PC and shows a button on videos it can grab.

- Segmented downloads: one file is fetched in several pieces at once, with pause, resume and a speed limit.
- Stream detection: finds HLS, DASH and direct video files on the page you're watching, and offers to download them.
- A catch box: a small window that shows each download the extension caught and lets you choose the folder before it starts.
- Alt+click: hold Alt while clicking a link and the browser downloads it the normal way, skipping Goatload.

Requires the Goatload app, installed on the same PC. Without it the extension does nothing.

## Privacy practices tab

### Single purpose

Hands the downloads and videos the user starts in the browser to the Goatload download manager installed on the same PC.

### Permission justifications

- `downloads`: Sees each download the browser starts so it can hand it to the Goatload app, then cancels and erases the browser's own copy so the file isn't downloaded twice.
- `downloads.ui`: Turns off the browser's download bubble once the Goatload app answers, since Goatload shows its own progress for the downloads it takes over.
- `nativeMessaging`: The only way the extension talks to the Goatload app on this PC. It sends the download or video details to the app and gets back its answer and its rules (minimum size, excluded file types). Nothing else is reachable this way.
- `cookies`: Reads the cookies of the site a download or video comes from and passes them to the local Goatload app, so it can fetch files that need the user to be signed in. Cookies are never sent anywhere else.
- `contextMenus`: Adds "Download with Goatload" and "Download privately with Goatload" to the right-click menu on links, images, videos and pages.
- `storage`: Keeps the rules the app sends and the list of video streams seen in each open tab, so they survive the service worker being stopped.
- `webRequest`: Watches the response headers of page requests to notice HLS, DASH and video responses, so the toolbar button can show how many videos the tab has. It only reads addresses and content types; it never blocks or changes a request.
- `host permission` (all sites): Downloads and videos can come from any site, so the download catcher, the video detection and the cookie lookup need every site. The content scripts on every page only add Alt+click (skip Goatload once) and the button over a playing video.

### Remote code

No, I am not using remote code. (All code is in the package; the extension loads nothing from the network.)

### Data usage

What user data the extension handles (it is only passed to the Goatload app on the same PC, never off the device). Tick:

- Web history: the address of a download and of the page it came from, and the address of the page whose video is grabbed.
- Authentication information: the cookies of the site a download or video comes from.
- Website content: the page title and the video stream addresses found on the page.

Leave the others unticked. Tick all three certifications (no selling or transferring to third parties, no use unrelated to the single purpose, no use for creditworthiness or lending).

### Privacy policy

`store/privacy.md`, put on a public page (the dashboard needs an address; the store requires a policy from every item that handles user data).

## Distribution tab

- Payments: free.
- Visibility: **Unlisted** (no store listing or search; installs from the item's address, and the Goatload installer's update entry can install it). Not Private: a Private item is served only to signed-in testers, so the installer's entry couldn't fetch it.
- Regions: all.

## Test instructions (optional)

The extension needs the Goatload desktop app on Windows. Without it the extension loads, the right-click menu falls back to a normal browser download, and the video button says "Goatload not running".
