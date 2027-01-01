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
- **Video:** from video sites, which mostly stream in pieces (HLS `.m3u8`, DASH `.mpd`),
  sometimes plain `.mp4`.
- **Torrents:** `.torrent` files and magnet links.

He does not use private or incognito windows. He wants a **private mode** so chosen downloads
stay off the screen when someone walks past.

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

- Scheduler, multiple named queues, whole-site spider (Grab, added after 1.0, takes one page or one folder listing
  three deep), "Tell a friend", speed-test extras.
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
- **File names:** the server's own name (`Content-Disposition`, `filename*` before `filename`) wins; then a
  real file name from the browser, then the address after redirects, then the first address. A title or link
  text is only the last resort. A name without an extension gets one from the server's content type, and a
  finished file that still has none gets it from its first bytes, never a program's: that one only comes from
  the server or the address. The category follows what the file is, unless he picked one. Start
  waits for the server's answer (10 seconds at most).
- **A name typed without an ending** (Chris's wish: prompt, but allow it). When he types a name in the catch box
  and leaves the extension out ("v1.1" and "Mr. Goat" have none), Start and Later ask first: **Add .zip** (the
  real one, Enter), **Save without it**, or **Cancel** back to the box with the name selected. When nobody knows
  the real one: **Save anyway** or **Go back**. A name he agreed to is kept to the letter, also after a restart:
  nothing is added when the file is finished. Downloads that start without the box never ask and follow the rule above.
- **A link the site refuses** (401, 403, 410) before the first byte shows "The site refused this link, it may have
  expired. Open the page and press Download again".
- **Same filename already exists** (Vickie's call): add ` (2)`, ` (3)`; never overwrite.

## Browser extension

One Manifest V3 codebase; a build step makes the Chromium package (Chrome, Edge) and the Firefox
package.

- **Catching downloads:** listens to `downloads.onCreated`; for downloads that match the rules it
  cancels and erases the browser's download (so it's not in the browser's list either) and sends
  URL, final URL, referrer, filename, size, MIME type, cookies for that URL, and user agent to
  Goatload. If Goatload doesn't answer in time (10 seconds in Edge and Chrome, 3 in Firefox), it lets
  the browser download.
- **The browser's own question** ("What do you want to do with ...?", Edge's and Chrome's setting to ask
  before each download). The browser asks once it knows the file name, so in Edge and Chrome the
  extension also listens to `downloads.onDeterminingFilename` and holds the name, without changing it,
  until Goatload has answered. A download Goatload takes is gone before the question; one the browser
  keeps gets its question as usual, with the browser's download pop-up switched on so it shows. A
  "yes" that arrives after the 10 seconds still removes the browser's copy and its open question, so a
  file is never downloaded twice. Firefox has no such event and works as before.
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

Threat model: someone glancing at the screen or opening the app while the user is logged in. Not a
forensic or "another person with the user's password" defense.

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
│ All        │[–] Name              Size    Progress   Speed ETA│
│ Downloading│[✓] ubuntu-26.04.iso  6.1 GB  ▓▓▓▓▓▒░░  31 MB/s 2m│
│ Finished   │[ ] blender-5.2.zip   412 MB  done                │
│ Seeding    │ ...                                              │
│ ── types ──│                                                  │
│ Programs   │                                                  │
│ Video      ├──────────────────────────────────────────────────┤
│ Torrents   │ details: segments, source URL, folder, log      │
│ 🔒 Private │                                                  │
└────────────┴──────────────────────────────────────────────────┘
```

- **Selecting rows:** a box at the left of each row, and one in the header that picks every row in
  the current view or none (a dash when only some are picked). A ticked box and a selected row are
  the same thing, so Ctrl+click, Shift+click, Ctrl+A, Space (ticks the focused row) and Esc (clears)
  work too. The toolbar, the right-click menu (Resume, Pause, Open folder, Mark private, Delete) and
  the Delete key act on every selected row: an action is on when at least one selected row can take
  it and skips the rest (Resume skips finished ones, Pause stopped ones; a magnet still fetching its
  metadata takes both). Delete asks once ("Remove
  5 downloads?") with the same keep-or-delete-the-files choice, naming no private download. Open
  folder opens each folder once. Opening the file itself (Enter, double-click) is for one row.
  The details pane shows the row when exactly one is selected, else "5 selected · 1.2 GB". The
  selection stays through the live updates; rows a view change or the private lock hides drop out.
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
  account Chris signs up for himself). Live since 2026-12-28. The native host
  manifest allows both the unpacked ID and the store ID. The store listing describes a download
  manager with stream detection and names no sites (store policy risk; if review rejects it,
  fallback is the unpacked build and living with the warning, Chris's call then).
- Chrome: unpacked with the pinned ID (Chrome doesn't nag) until the Chrome Web Store listing; then the store copy.
  Firefox: the add-on listed on addons.mozilla.org (AMO), which Firefox updates by itself; the installer no longer
  ships an `.xpi`.
- **Store pages on the installer's last page.** One checkbox per store, "Get Goatload for Firefox / Chrome / Edge",
  each shown only when that browser is installed (its exe from the App Paths registry key, per-user first), and each
  opening the store page in that browser, not the default one. Ticked on a first install, unticked on an upgrade (the
  extension is there already); never run on a silent install. The page addresses live in one table,
  `installer/store-pages.json`; one whose store ID (`extension/ids.json`) isn't set
  isn't offered. Filling in the ID is the only step to turn it on: `build-installer.ps1` reads both files.
- First milestone that lets Chris drop IDM: app + Edge extension (unpacked is fine to start).
- Updates: manual in v1 (run the new installer; it keeps data and unfinished downloads).

## Command line and MCP

Everything the app's windows and tray menu can do is also a command, so Goatload can be run from a terminal, a
script or an AI assistant.

- **One catalog.** `Goatload.Core/Commands/Catalog.cs` lists every command: its name (`torrent start`), its MCP tool
  name (`start_torrent`), a one-line summary, typed arguments, and flags (read-only, destructive, private). The
  running app serves the catalog over its per-user pipe (a `cmd` message); `CommandRunner` checks the arguments
  against the catalog and runs them with the same rules as the windows (folder checks, the private folder, the
  Settings window's ranges). The command line and the MCP server are both built from the catalog, so a command added
  there shows up in both. Tests fail when a button, menu or tray item has no command (or isn't listed as
  window-only), when a setting has no key, or when a catalog entry has no handler.
- **`goatload`** is a console exe, `cli\goatload.exe` in the install folder (its own folder because Windows names
  ignore case and `Goatload.exe` is the app); the installer puts that folder on the user's PATH and takes it off at
  uninstall. If Goatload isn't running, the first command starts it in the tray, as the browser bridge does.
  - Downloads: `add <url>... [--folder] [--category] [--name] [--later]`, `list [--view]`, `show <id>`,
    `pause <id>...`, `resume <id>...`, `pause-all`, `remove <id>... [--delete-files]`, `open <id>`, `open-folder <id>`.
  - `video add <page> [--quality 1080|best]`, `video qualities <page>`.
  - `torrent add <magnet|file>`, `torrent files <id>`, `torrent start <id> [--files 1,3]`, `torrent cancel <id>`,
    `torrent links`, `torrent claim-links`.
  - `settings list`, `settings get <key>`, `settings set <key> <value>`: every setting of the Settings window.
  - `extension status`, `extension setup`; `app status`, `app open`, `app quit`.
  - `private status|unlock|lock|mark|sites|sites add|sites remove|folder|pin|setup|reset-pin`.
  - Tables by default, `--json` on every command for scripts, `--help` on every command and group.
  - Exit codes: 0 done, 1 failed, 2 wrong usage, 3 Goatload can't be reached, 4 no such download, 5 private is locked.
  - Commands that delete something (`remove`, `private reset-pin`) do nothing without `--yes`.
- **`goatload mcp`** is a stdio MCP server (the official C# SDK) for Claude Desktop, Claude Code, Cursor, VS Code and
  other MCP clients. Its tools are the catalog's, minus the private commands and `open` (opening a downloaded file
  can run it). Tools that delete are marked destructive, so the client asks first. Local only: there is no network
  listener, and the pipe only answers the same Windows user.
- **Private mode.** For the MCP server private downloads don't exist: they aren't listed or counted, a private id is
  "no such download", it can't add private downloads, and a link on the private sites list is refused rather than
  added publicly. The command line sees private downloads only after `goatload private unlock`, which asks for the
  PIN at a no-echo prompt (never as an argument or from piped input, so it stays out of shell history and out of an
  assistant's context). The app answers with a token that lasts 5 idle minutes, like the window's unlock; the
  command line keeps it in the data folder (DPAPI) until it runs out or `goatload private lock`. The MCP server never
  reads it. Five wrong PINs lock unlock out for 5 minutes. An assistant that can also run shell commands could use
  the command line while it is unlocked, so lock it when done.
- **Browsers can't use it.** The native messaging host forwards only the extension's own messages, never `cmd`.

## Testing

- Core logic (rules, categorizing, private matching, PIN, store, aria2 RPC client) gets unit
  tests; aria2 integration tests run against the real aria2c and a local test HTTP server
  (segmented download, pause/resume, resume after killing aria2).
- yt-dlp path tested against a local HLS stream served by the test server.
- **Real-site check:** the release check is grabbing a video from a real streaming site through
  Edge, by hand. No site names in code, tests or commits: the private-site list starts empty and
  the first-run setup asks the user to fill it.
- Extension: tests for rule matching and message shape; manual check in Chrome, Edge, Firefox.
- Command line and MCP: unit tests for the catalog, argument parsing, settings keys and every command (on a fake
  engine); end-to-end tests run `goatload.exe` against a real `Goatload.exe` in its own data folder
  (`GOATLOAD_DATA`), and talk MCP to `goatload mcp` (handshake, tools list, calls).
- A benchmark note: same large file through IDM and Goatload on Chris's connection.

## Left to the builder

Installer tool, project layout, MVVM details, exact UI layout within the direction above, toast
library, how the extension's video button looks, logging.
