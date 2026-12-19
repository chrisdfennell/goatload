# Edge Add-ons listing

Fields for Partner Center. Nothing here is submitted automatically.

- Name: Goatload
- Summary: Hands your downloads and the videos you're watching to the Goatload download manager on this PC.
- Category: Productivity
- Visibility: **Hidden** (not searchable; installed only from the link Partner Center gives)
- Logo: `store-logo-300.png` (300x300; `Goatload.exe --export-art <folder>` writes it)
- Privacy policy: `store/privacy.md` (Chris picks where it is hosted if Partner Center asks for an address)

## Description

Goatload is a download manager for Windows. This extension is its bridge to the browser: it hands your downloads to the Goatload app on your PC and shows a button on videos it can grab.

- Segmented downloads: one file is fetched in several pieces at once, with pause, resume and a speed limit.
- Stream detection: finds HLS, DASH and direct video files on the page you're watching, and offers to download them.
- A catch box: a small window that shows each download the extension caught and lets you choose the folder before it starts.
- Alt+click: hold Alt while clicking a link and the browser downloads it the normal way, skipping Goatload.

Requires the Goatload app, installed on the same PC. Without it the extension does nothing.

## Permissions: why each one

- `downloads`: sees the downloads the browser starts so it can pass them to Goatload, and cancels the browser's own copy.
- `downloads.ui`: hides the browser's download shelf for a download Goatload took over.
- `nativeMessaging`: talks to the Goatload app on this PC; nothing else is reachable this way.
- `cookies`: reads the cookies of the site a download comes from, so Goatload can fetch files that need you to be signed in.
- `contextMenus`: adds "Download with Goatload" to the right-click menu.
- `storage`: remembers the rules the app sends (minimum size, excluded file types) and the state of open tabs.
- `webRequest`: watches page requests to notice video streams; it only looks at addresses and response types.
- `host access` (all sites): downloads and videos can be on any site, so the extension needs to see them everywhere; the Alt+click and video-button scripts run on every page.

## Screenshots (1280x800: `artifacts/store-assets/edge/`, made by `dev/Goatload.StoreArt`)

1. The Goatload main window with a few ordinary software downloads in progress.
2. The catch box over a browser window, showing an ordinary software download.
