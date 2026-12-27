<p align="center">
  <img src="docs/images/goatload-mark.svg" width="96" height="96" alt="The Goatload mark: a gold goat's head on a barn-red tile">
</p>

<h1 align="center">Goatload</h1>

<p align="center"><a href="https://github.com/chrisdfennell/goatload/releases"><img src="https://chrisdfennell.github.io/img/badges/repo/goatload.svg" alt="Downloads, newest release, stars and license"></a></p>

<p align="center">
  A free download manager for Windows that takes over your browser's downloads and pulls each file over many connections at once.
</p>

<p align="center">
  <a href="https://goatload.win">goatload.win</a> ·
  <a href="#install">Install</a> ·
  <a href="#build-it-yourself">Build it yourself</a> ·
  <a href="https://goatload.win/privacy/">Privacy</a> ·
  <a href="https://github.com/chrisdfennell/goatload/issues">Issues</a>
</p>

<p align="center">
  <a href="https://github.com/chrisdfennell/goatload/actions/workflows/build.yml"><img src="https://github.com/chrisdfennell/goatload/actions/workflows/build.yml/badge.svg?branch=main" alt="Build status"></a>
</p>

![The Goatload window in the dark Dusk theme: a list of downloads, two of them in progress with their connections drawn as separate strands in the progress bar, one torrent seeding, and the rest done.](docs/images/main-dusk.png)

I wrote Goatload to replace IDM. It does the things I used IDM for: click a link, a box comes up, the file lands in a folder by type, and it gets there fast. No license key, no nag screens, no trial clock.

Goatload: like a boatload, but goats. Goats eat everything, and so does this.

## What it does

Goatload runs [aria2](https://aria2.github.io/) for files and torrents and [yt-dlp](https://github.com/yt-dlp/yt-dlp) with [ffmpeg](https://ffmpeg.org/) for video, and puts one window and one browser extension in front of them.

**Many pulls per file**

- Each download is split into pieces and fetched over up to 16 connections at once.
- The progress bar draws those pieces as strands filling in, so you can watch the connections work.
- Pause and resume whenever you like, and set a speed limit and how many downloads run at once in Settings.
- A half-done download survives a dropped connection, a crash or a reboot and picks up where it stopped. 20 GB ISOs included.
- A file with the same name already in the folder gets ` (2)` on the end. Nothing is overwritten.

**Takes over the browser**

- Extensions for Edge, Chrome and Firefox hand each download to Goatload with the site's cookies, referrer and user agent, so links that need you signed in still work.
- Hold **Alt** while you click a link and the browser downloads it the usual way, just that once.
- Files under 1 MB and the types on your exclusion list stay in the browser. Both are settings.
- If Goatload can't be reached, the browser downloads the file itself. A download is never lost.
- Right-click a link, image, video or page for **Download with Goatload** or **Download privately with Goatload**.

**The catch box**

![Goatload's catch box in front of a browser: the file name, its size, a category, the target folder, a Private checkbox, and the Cancel, Later and Start buttons.](docs/images/catch-box.png)

Every caught download opens this box on the screen the browser is on: name (editable), size, category, folder, and a private toggle. **Start** starts it, **Later** adds it paused, **Cancel** means nothing gets downloaded. If you'd rather skip the box, a setting turns it off and downloads just start.

**Grabs the video you're watching**

- The extension spots video on the page (HLS `.m3u8`, DASH `.mpd`, plain `video/*` and `<video>` elements) and puts a Goatload button over the player, with a count on the toolbar icon.
- Click it, pick a quality, and you get one `.mp4`. yt-dlp fetches it, ffmpeg joins the pieces without re-encoding, so the file is ready seconds after the download ends.
- Highest resolution first; at the same resolution it prefers H.264/AAC so the file plays everywhere.
- yt-dlp updates itself about once a day (a failed check is tried again a few hours later), so sites that change their players keep working.
- DRM streams (Netflix and the like) can't be saved, and Goatload doesn't try.

**Torrents and magnets**

- Goatload opens `magnet:` links and `.torrent` files. The installer asks whether it should; you can say no.
- A magnet shows "Getting info" while it fetches the file list. Then you get every file with its size, all ticked, and untick what you don't want.
- It seeds to a ratio of 1.0 and stops. Change the ratio, or stop as soon as it's done, in Settings. The BitTorrent port is fixed, so you can forward it.

**Grab a whole page**

- Paste a page's address in Add URLs instead of a file's, and Goatload offers **Grab files from this page**: every file the page links to, in a list with checkboxes, sizes and types.
- Everything is ticked except checksums and signatures. Narrow it with the filter box or the type chips (only `.zip`, only `.pdf`), and the total of what's ticked shows under the list.
- archive.org items (`archive.org/download/<item>` or `/details/<item>`) come from archive.org's own file list, so names, sizes and subfolders are exact. archive.org's own files about the item (metadata, thumbnails, its torrent) are hidden until you tick **Show archive.org extras**.
- Folder listings ("Index of /...") and ordinary pages work too. **Include subfolders** goes into a listing's folders, three deep at most. Goatload reads the page's HTML and doesn't run its scripts, so links a script adds later aren't seen.
- The files go into one folder named after the item or page, in your download folder, with the item's subfolders kept. Each is its own download, under the usual limit on how many run at once. Nothing starts until you click **Download**.
- From a terminal: `goatload grab <page> --only .zip` lists what it would get; add `--yes` to queue it.

**Private, behind a PIN**

- Downloads from sites on your private list, sent with "Download privately", or marked private in the app go to their own hidden folder and never show in the main list.
- They sit in a **Private** section behind a 4 to 8 digit PIN. It locks again when you minimize, close to the tray, or leave it alone for five minutes.
- No thumbnails, no names in toasts ("Download finished" is all they say), the tray tooltip or the taskbar, nothing in Windows' Recent files, and nothing left in the browser's download list.
- Their records are encrypted with Windows' own data protection, tied to your account.
- Forgot the PIN? Reset it. That clears the private list from Goatload; the files stay in the private folder.

This keeps private downloads off the screen when someone walks past. It isn't meant to stop someone who has your Windows password.

**Categories and folders**

Compressed, Documents, Music, Programs, Video, Torrents and Other, each with its own folder under `Downloads\Goatload` that you can change. Views for All, Downloading, Finished, Seeding and Failed.

**Select several at once**

Every row has a checkbox, and the one in the header checks the whole view. Ctrl+click, Shift+click and Ctrl+A work too. Resume, Pause, Delete, Mark private and Open folder act on everything selected, and Delete asks once.

**Runs from a terminal**

Every button has a command: `goatload add <link>`, `goatload list`, `goatload pause 3 4 7`, `goatload settings set ...` and the rest, each with `--help` and `--json`. The installer puts `goatload` on your PATH. `goatload mcp` runs an MCP server, so an AI assistant can drive Goatload for you; private downloads stay invisible to it. The commands and the setup for each assistant are on [goatload.win/ai](https://goatload.win/ai/).

**Sits in the tray**

Close the window and Goatload keeps working from the tray, with the total speed in the tooltip. Double-click the icon to bring the window back. It can start with Windows. It comes in two themes: Dusk, the dark one up top, and Hayloft for daylight.

![The same Goatload window in the light Hayloft theme: cream background with gold progress bars.](docs/images/main-hayloft.png)

**What it doesn't do**

No scheduler, named queues or whole-site crawler (Grab takes one page, or one folder listing and its subfolders). No Mac or Linux version. If you need those, IDM and friends still exist.

## Install

**Windows 11, 64-bit.** The installer is per-user, so no admin rights are needed. It puts Goatload in `%LOCALAPPDATA%\Programs\Goatload` with aria2, yt-dlp and ffmpeg inside, registers the browser extensions' native messaging host for Edge, Chrome and Firefox, and offers to handle magnet links and `.torrent` files and to start with Windows. Its last page offers the extension's store page for each browser you have (Firefox and Chrome now, Edge once it's approved) and opens it in that browser.

It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64). The installer checks for it and tells you if it's missing; it doesn't download it for you.

**Getting the installer**

- **Releases:** download `Goatload-Setup-<version>.exe` from the [latest release](https://github.com/chrisdfennell/goatload/releases/latest). It isn't code-signed yet, so Windows SmartScreen may stop it the first time: choose **More info**, then **Run anyway**.
- **Latest build:** every push to `main` builds the installer. Open the newest green run of the [Build workflow on main](https://github.com/chrisdfennell/goatload/actions/workflows/build.yml?query=branch%3Amain), and download the `goatload-<commit>` artifact at the bottom (you need to be signed in to GitHub). It holds `Goatload-Setup-<version>.exe` and the extension zips. Artifacts are kept for 30 days.
- **Build it yourself:** see [below](#build-it-yourself).

Updating is the same: run the newer installer. It quits Goatload first and keeps your download list, settings and unfinished downloads.

**The browser extensions**

Chrome's and Firefox's are in their stores; Edge's is still in review:

| Browser | Store | Status |
|---|---|---|
| Microsoft Edge | Edge Add-ons | In review |
| Firefox | [Firefox Add-ons](https://addons.mozilla.org/en-US/firefox/addon/goatload/) | Published |
| Google Chrome | [Chrome Web Store](https://chromewebstore.google.com/detail/goatload/dmgmkklggnbfeldbmjiaanibpmolnidm) | Published |

Edge's link goes here and on [goatload.win](https://goatload.win) once it's approved. Until then, in Edge: open `edge://extensions`, turn on Developer mode, choose **Load unpacked**, and pick `%LOCALAPPDATA%\Programs\Goatload\extension`. That copy has the same extension ID the installer registered, so it talks to the app right away. (Edge reminds you about unpacked extensions at every start, which is one reason for the store listing.)

## Privacy

Everything stays on your computer. No account, no telemetry, no ads, no update check of Goatload's own.

The app connects to the sites you download from, to a torrent's trackers and peers, and to GitHub when yt-dlp checks for its own update: once a day after a successful check, every six hours or so while the check keeps failing. That's the list. The extension only talks to the app on the same PC, over the browser's native messaging channel.

The cookies and referrer a download needs are stored encrypted and deleted as soon as it finishes. One exception: while a video job runs, yt-dlp reads that site's cookies from a plain-text file in `%LOCALAPPDATA%\Goatload\tmp`. The file is deleted when the job ends, or at the next start if Goatload crashed. The full policy is at [goatload.win/privacy](https://goatload.win/privacy/).

## How it's put together

```
 Browser (Edge / Chrome / Firefox)
   Goatload extension (Manifest V3, one codebase)
        │  native messaging: JSON over stdin/stdout
        ▼
 Goatload.exe --native-host      short-lived, started by the browser
        │  named pipe, this user only
        ▼
 Goatload.exe                    WPF app in the tray, single instance
   ├─ SQLite store: downloads, categories, rules, private records (DPAPI)
   ├─ aria2c.exe    HTTP/FTP and BitTorrent, JSON-RPC on 127.0.0.1 with a random port and secret
   ├─ yt-dlp.exe    one process per video job
   └─ ffmpeg.exe    joins the video's pieces into one .mp4, no re-encode
```

One exe, two roles. The browser starts `Goatload.exe --native-host`, which passes each message to the running app over a named pipe and starts the app in the tray if it isn't running. A second launch, from a magnet link or a double-clicked `.torrent`, hands its arguments to the first one the same way and exits.

Resuming is Goatload's job rather than aria2's: on start it re-adds every unfinished download from its own database, and aria2 carries on from its `.aria2` control file. The longer version, with the reasons, is in [docs/design.md](docs/design.md).

```
src/
  Goatload.App/        the WPF app: windows, themes (Dusk, Hayloft), tray, native host entry
  Goatload.Core/       downloads, aria2 RPC client, yt-dlp runner, store, rules, private mode, setup
tests/
  Goatload.Core.Tests/         unit tests
  Goatload.Integration.Tests/  against the real aria2c, yt-dlp and ffmpeg and a local test server
extension/             the browser extension (Chromium and Firefox manifests from one source), with node tests
installer/             Inno Setup script for the per-user installer
scripts/               fetch the engines, build the installer, pack the extensions, dev installs
store/                 store listing texts and the extension's privacy text
docs/                  design notes, store guides, the release check
```

## Build it yourself

You need:

- the [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) named in [`global.json`](global.json) (10.0.405 or a later feature band)
- [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows) (`pwsh`)
- [Node.js](https://nodejs.org/) 22 or later, for the extension tests and packaging
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer (`winget install JRSoftware.InnoSetup`)

```powershell
git clone https://github.com/chrisdfennell/goatload.git
cd goatload

# The engines: aria2, yt-dlp and ffmpeg, pinned by version and checked by SHA-256, into tools\ (git-ignored).
pwsh scripts/get-tools.ps1

# Tests
dotnet test tests/Goatload.Core.Tests
dotnet test tests/Goatload.Integration.Tests
cd extension; npm test; cd ..

# The installer: fetches the engines, runs both test projects, publishes, compiles installer\Goatload.iss.
# Writes artifacts\Goatload-Setup-<version>.exe
pwsh scripts/build-installer.ps1

# The extension packages for the stores: artifacts\goatload-{edge,chrome,firefox}-<version>.zip
pwsh scripts/pack-extension.ps1
```

The version lives in [`Directory.Build.props`](Directory.Build.props), and `extension/manifest.json` has to match it (`pack-extension.ps1` refuses to pack if it doesn't).

For working on it without the installer, `scripts/install-local.ps1` publishes to `%LOCALAPPDATA%\Programs\Goatload` with the engines and the unpacked extension, and `scripts/register-dev.ps1` registers a Debug build's native host for Edge and Chrome (`-Handlers` to also take over magnet links and `.torrent` files, `-Unregister` to undo it).

## Contributing

Bug reports and ideas go in [Issues](https://github.com/chrisdfennell/goatload/issues). Say what you clicked, what you expected, and what Goatload did instead.

`main` is protected: changes come in as pull requests, and the [Build](https://github.com/chrisdfennell/goatload/actions/workflows/build.yml) check (extension tests, both .NET test projects, the installer and the extension packages) has to pass before anything merges.

## Credits

Goatload does the paperwork; these projects do the hauling. It ships them as separate, unmodified programs in `tools\`, each with its license text, at the versions pinned in [`scripts/get-tools.ps1`](scripts/get-tools.ps1):

| Engine | Used for | Build | License |
|---|---|---|---|
| [aria2](https://aria2.github.io/) | HTTP/FTP downloads, torrents, magnets | [1.37.0, win-64bit](https://github.com/aria2/aria2/releases/tag/release-1.37.0) | [GPL-2.0-or-later](https://github.com/aria2/aria2/blob/master/COPYING) |
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | finding and fetching video streams | [2026.12.12](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.12) | [Unlicense](https://github.com/yt-dlp/yt-dlp/blob/master/LICENSE) |
| [FFmpeg](https://ffmpeg.org/) | joining video pieces into one `.mp4` | [9.1 essentials, gyan.dev](https://www.gyan.dev/ffmpeg/builds/) | [GPL-3.0](https://www.gyan.dev/ffmpeg/builds/) (the gyan.dev builds include GPL libraries) |

Also: [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) and [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) for the database, and [Inno Setup](https://jrsoftware.org/isinfo.php) for the installer. Thanks to everyone who works on them.

## License

Goatload is released under the [MIT License](LICENSE). The bundled engines keep their own licenses, listed above.

![Goatload: Downloads, hauled home. The goat mark and a hay wagon outside a red barn at dusk.](docs/images/marquee.png)

<p align="center">Made by Chris Fennell. The Fennells keep goats.</p>
