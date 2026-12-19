# Goatload: design

Date: 2026-12-19. Owner: Chris. Status: draft, waiting for Chris's approval.

## Why

Chris uses Internet Download Manager (IDM) every day and is tired of its license. Goatload
replaces it for his own use: it does what he uses IDM for, at least as well, and fits into his
day the same way (click a download link, it gets caught, it's fast). It has no license, no nags,
no trial. "Goatload": like a boatload, but goats, which eat everything (and the Fennells keep goats).

Success: Chris uninstalls IDM and doesn't miss it.

## What he downloads (his words, summarized)

- **Software:** big files from ordinary download links.
- **Adult video:** from video sites, which mostly stream in pieces (HLS `.m3u8`, DASH `.mpd`),
  sometimes plain `.mp4`.
- **Torrents:** `.torrent` files and magnet links.

He does not use private or incognito windows. He wants a **private mode** so these downloads
are not on screen when the kids walk past.

## Goals

1. **Fast, robust ordinary downloads.** Segmented (many connections per file), pause/resume,
   resume after a dropped connection, app crash or reboot, without losing progress. A 20 GB file
   must survive a restart.
2. **Browser takeover.** Chrome, Edge and Firefox extensions catch downloads and hand them to
   Goatload, carrying the cookies, referrer and user agent so logged-in and protected links work.
   If Goatload can't be reached, the browser downloads normally (never lose a download).
3. **Video grabbing.** The extension spots video on a page and offers a download button. Goatload
   saves it as one `.mp4` at the best quality available, with a quality choice when there are several.
4. **Torrents and magnets.** Goatload is the Windows handler for `magnet:` links and `.torrent`
   files. Before starting, the user picks which files in the torrent to get. Seeds to ratio 1.0 by
   default, then stops (setting).
5. **Private mode** (details below).
6. **Light.** Sits in the tray all day. Target: under about 100 MB of memory idle, including the
   engines.

## Non-goals (v1)

Things IDM has that Chris didn't mention; left out until he asks.

- Scheduler, multiple named queues, site grabber/spider, "Tell a friend", speed-test extras.
- DRM-protected streams (Netflix, Disney+ and the like). Not possible, not attempted.
- macOS/Linux. Windows 11 only.
- Publishing the extensions in the Chrome Web Store or Microsoft Edge Add-ons (see Distribution).
- Windows Hello unlock (PIN only in v1; Hello is a likely v2).
- Cloud sync, accounts, telemetry of any kind.

## Anti-goals (failure even if it "works")

- Any nag, ad, license screen or phone-home.
- Slower than IDM on the same file and connection.
- A private download leaking: its filename or thumbnail in the main list, a toast, the tray
  tooltip, the taskbar, Windows' Recent files, or the browser's download list.
- Losing a partly finished download on crash, reboot or update.
- Bloat (an Electron-size install or memory use).

## Constraints

- Windows 11, per-user install, no admin needed (registry under `HKCU`).
- .NET 10 (LTS; SDK installed). WPF for the app (Chris's pick: C# so he can read the code).
- Personal use, not distributed. Bundling GPL tools (aria2, ffmpeg) as separate executables is fine
  for that; if it's ever distributed, licensing gets a fresh look.
- Must look like its own app, not an AI template and not an IDM clone (Chris's standing design rule).

## Approaches considered

1. **C# + WPF app, with aria2, yt-dlp and ffmpeg bundled as engines.** Picked by Chris. He reads
   C#; Windows features (tray, toasts, protocol handlers, DPAPI, later Windows Hello) are built in;
   small install.
2. Tauri (Rust core, HTML/CSS UI) with the same engines. Easier to make pretty, but Chris doesn't
   read Rust and Windows glue costs more. Not picked.
3. Electron. Dropped: ~150 MB install, hundreds of MB in RAM to sit in the tray.
4. Writing our own HTTP/torrent engine. Dropped: months of work to end up with a worse aria2.

## Architecture

```
 Browser (Chrome / Edge / Firefox)
   extension (Manifest V3, one codebase)
        │  native messaging (stdin/stdout JSON)
        ▼
 Goatload.exe --native-host   (short-lived, started by the browser)
        │  named pipe (per-user)
        ▼
 Goatload.exe   (WPF app, tray, single instance)
   ├─ Core: download store (SQLite), rules, categories, private mode
   ├─ aria2c.exe   child process, JSON-RPC on 127.0.0.1, random port + random secret
   ├─ yt-dlp.exe   one process per video job (self-updates)
   └─ ffmpeg.exe   used by yt-dlp to join pieces into .mp4
```

- **One exe, two roles.** `Goatload.exe` is the app; `Goatload.exe --native-host` is the native
  messaging host the browsers start. The host forwards each message to the running app over a
  named pipe, and starts the app (tray, no window) if it isn't running.
- **Single instance.** A second launch (including from a magnet link or `.torrent` double-click)
  passes its arguments to the running instance over the same pipe and exits.
- **aria2** does HTTP/HTTPS/FTP and BitTorrent/magnets. Goatload starts it with RPC enabled on
  loopback only, a random secret, a session file so unfinished work comes back after restarts, and
  stops it on exit. Defaults: split 16, max 16 connections per server, 3 downloads at once
  (setting), DHT on, BitTorrent listen port fixed (setting) so Chris can forward it.
- **yt-dlp** handles video. Goatload runs it with the page URL first (best quality, site-aware),
  passing the browser's cookies and user agent. If yt-dlp doesn't know the site, it falls back to
  the stream URL the extension sniffed (`.m3u8` / `.mpd` / direct media), with the page as referrer.
  Progress is read from yt-dlp's output. Goatload runs `yt-dlp -U` at most once a day.
- **Storage:** SQLite in `%LOCALAPPDATA%\Goatload`. Every download is one record: source (URL,
  page), kind (file / video / torrent), category, target path, status, sizes, private flag,
  timestamps, and the request headers it needs (cookies, referrer, user agent), encrypted with
  DPAPI and deleted when the job finishes.
- **Resume is Goatload's job, not aria2's session file** (Vickie's call: aria2's session file
  stores Cookie headers in plain text). aria2 runs without `--save-session`; on start, Goatload
  re-adds every unfinished job from SQLite with its decrypted headers, and aria2 picks up the
  partial file from its `.aria2` control file. If the server rejects the old cookies, the job shows
  "Link expired, click the link again"; the next catch of the same URL resumes the existing
  partial file. Video jobs resume the same way (yt-dlp keeps its `.part` files).
- **Video format** (Vickie's call): highest resolution first; at equal resolution prefer H.264/AAC
  so the `.mp4` plays everywhere; never re-encode, only join/remux (`--merge-output-format mp4`),
  so a video job finishes seconds after its download does.
- **Same filename already exists** (Vickie's call): add ` (2)`, ` (3)`; never overwrite.

## Browser extension

One Manifest V3 codebase; a build step makes the Chromium package (Chrome, Edge) and the Firefox
package.

- **Catching downloads:** listens to `downloads.onCreated`; for downloads that match the rules it
  cancels and erases the browser's download (so it's not in the browser's list either) and sends
  URL, final URL, referrer, filename, size, MIME type, cookies for that URL, and user agent to
  Goatload. If Goatload doesn't answer within a couple of seconds, it lets the browser download.
- **The catch box** (Chris's pick: a box, like IDM). Goatload answers the extension at once
  ("accepted", so the browser's download is canceled), then shows a box in front: filename
  (editable), size, folder and category, private toggle, and for video a quality list. Buttons:
  **Start**, **Later** (added paused) and **Cancel** (nothing is downloaded). The box opens on the
  screen the browser is on. A setting can switch the box off for a silent start.
- **Rules:** catch everything except files under 1 MB and a type exclusion list (both settings,
  edited in the app, sent to the extension). Holding **Alt** while clicking skips Goatload once.
- **Video:** watches network requests per tab for `.m3u8`, `.mpd` and `video/*` responses, and
  `<video>` elements on the page. When it finds video it shows a small Goatload button over the
  playing video and a count on the toolbar icon; the toolbar popup lists what was found with sizes
  or qualities when known. Click = send page URL + stream URLs + cookies to Goatload.
- **Right-click menu:** "Download with Goatload" and "Download privately with Goatload" on links,
  images, video and the page.
- **Pinned extension ID** (manifest `key` for Chromium, `browser_specific_settings` id for
  Firefox) so the native host registration can name it.

## Torrents

- Registers `magnet:` and `.torrent` under `HKCU\Software\Classes` on install (and offers to
  re-claim them in settings if another app takes them).
- Magnet: fetch metadata first (shown as "getting info"), then the file picker opens.
- File picker: tree of files with sizes, all checked by default, target folder.
- Seeding: until ratio 1.0 (setting: ratio, or "stop when finished"). Seeding torrents show as
  "Seeding" in the list with up/down totals.

## Private mode

Threat model: someone glancing at the screen or opening the app while Chris is logged in. Not a
forensic or "another person with Chris's password" defense.

- **What is private:** any download from a site on Chris's private list (domain and its
  subdomains), anything sent with "Download privately", and anything he marks private in the app.
  A private torrent is any torrent added while the private toggle in the add dialog is on.
- **Hidden from the main list.** Private downloads live only in a **Private** section of the
  category list, which shows a lock and no count. Opening it asks for a PIN (4-8 digits, stored as
  a salted PBKDF2 hash). It relocks when the window is minimized, closed to tray, or idle 5 minutes.
- **No traces:** no thumbnails; completion toasts say only "Download finished" with no name; tray
  tooltip and taskbar progress show no names; Goatload never adds private files to Windows' Recent
  list (open files with `ShellExecuteEx` flags that skip it, and don't call `SHAddToRecentDocs`);
  the extension erases the browser download entry (as for every caught download).
- **While locked:** total speed in the tray and title bar includes private downloads, but never
  their names or count (Vickie's call).
- **Forgot the PIN** (Vickie's call): "Reset PIN" removes all private records from Goatload and
  sets a new PIN; the files stay in the private folder.
- **Where files go:** a private folder Chris picks in settings, outside Downloads; the folder gets
  the Hidden attribute.
- **At rest:** private records in SQLite are encrypted with DPAPI (current user); aria2's session
  file is written to the app data folder, not next to the files.

## Categories and folders

Like IDM, by file type: Compressed, Documents, Music, Programs, Video, Torrents, Other, each with a
folder under `Downloads\Goatload\` (editable). Status views: All, Downloading, Finished, Seeding,
Failed. Private sits at the bottom of the tree.

## The app window

The look is the builder's job within this direction:

- **Character:** sturdy, quick, a little rowdy. **World:** a farm hauling yard at dusk: graphite
  and barn-red with hay-gold as the one accent, stamped/stenciled labels, a tiny goat mark.
- Dark by default (Chris runs IDM dark), light theme available.
- Signature: each download's progress bar shows its live segments (aria2 connections) as separate
  strands filling in, so you can see the parallel pulls.

Sketch:

```
┌ Goatload ───────────────────────────────────────────── ▢ – × ┐
│ [+ Add] [▶ Resume] [⏸ Pause] [✕ Delete] [⚙]   ↓ 48.2 MB/s     │
├────────────┬─────────────────────────────────────────────────┤
│ All        │ Name                 Size    Progress   Speed ETA│
│ Downloading│ ubuntu-26.04.iso     6.1 GB  ▓▓▓▓▓▒░░  31 MB/s 2m│
│ Finished   │ blender-5.2.zip      412 MB  done                │
│ Seeding    │ ...                                              │
│ ── types ──│                                                  │
│ Programs   │                                                  │
│ Video      ├──────────────────────────────────────────────────┤
│ Torrents   │ details: segments, source URL, folder, log      │
│ 🔒 Private │                                                  │
└────────────┴──────────────────────────────────────────────────┘
```

- Tray icon with total speed in the tooltip; double-click opens the window; closing the window
  goes to tray.
- Add URL dialog (paste URL(s); auto-fills from the clipboard), with folder, category, private
  toggle.
- Settings: folders, connections, concurrent downloads, speed limit, rules (min size, excluded
  types), torrent ratio and port, private sites and PIN, start with Windows, theme.

## Distribution and install

- A per-user installer (builder's choice of tool) to `%LOCALAPPDATA%\Programs\Goatload` that
  bundles aria2c, yt-dlp and ffmpeg, registers the native messaging host for Chrome, Edge and
  Firefox, the magnet and `.torrent` handlers, and optionally start-with-Windows.
- **Edge is Chris's daily browser.** Loading an unpacked extension makes Edge warn at every
  start, which breaks the no-nag anti-goal. So the Edge extension goes on **Microsoft Edge Add-ons
  with Hidden visibility** (not searchable, installable only from its link; free Partner Center
  account Chris signs up for himself). Until review passes, Chris runs it unpacked. The native host
  manifest allows both the unpacked ID and the store ID. The store listing describes a download
  manager with stream detection and names no sites (store policy risk; if review rejects it,
  fallback is the unpacked build and living with the warning, Chris's call then).
- Chrome: unpacked with the pinned ID (Chrome doesn't nag). Firefox: later; it needs an unlisted
  signed add-on on addons.mozilla.org, done when Chris asks.
- First milestone that lets Chris drop IDM: app + Edge extension (unpacked is fine to start).
- Updates: manual in v1 (run the new installer; it keeps data and unfinished downloads).

## Testing

- Core logic (rules, categorizing, private matching, PIN, store, aria2 RPC client) gets unit
  tests; aria2 integration tests run against the real aria2c and a local test HTTP server
  (segmented download, pause/resume, resume after killing aria2).
- yt-dlp path tested against a local HLS stream served by the test server.
- **Real-site check:** Chris's main video site is one big adult tube site, named to Vickie in chat
  and kept out of the repo (yt-dlp has an extractor for it).
  The release check is grabbing a video there through Edge, by hand. No site names in code,
  tests or commits: the private-site list starts empty and the first-run setup asks Chris to fill
  it (Vickie's call, so the repo can go public one day without awkwardness).
- Extension: tests for rule matching and message shape; manual check in Chrome, Edge, Firefox.
- A benchmark note: same large file through IDM and Goatload on Chris's connection.

## Left to the builder

Installer tool, project layout, MVVM details, exact UI layout within the direction above, toast
library, how the extension's video button looks, logging.
