# Aperture: downloads for offline play (phone and tablet) — design note

Status: draft 2026-12-07. Nothing is built. Four choices wait for the user (§10); the rest is a
proposal with defaults the user can change.

## 1. What and why

The user asked for Aperture on a phone or tablet to download films and episodes and play them where
the server cannot be reached: on a plane, a train, at a cabin. Today nothing works away from the
server: a launch that cannot reach it lands on the sign-in form with "Can't reach jellyfin.home".

- **Phone and tablet only.** A television stays at home with the server, so the Android TV build
  shows none of this (`android.software.leanback` present = no downloads).
- **The engine is plain .NET in `Aperture.Core`**, so the desktop can follow later at small cost
  (§10, choice 4).

## 2. What the viewer sees

- **A Download button** beside Play on a film's page and an episode's page. A season's page has
  **Download season**: the episodes not yet watched (its menu offers all of them). A card's menu has
  **Download** too. No series-wide button: a whole series is too big to start by accident.
- **Before it starts, a small sheet**: the quality (§3), each with its size ("Original · 4.2 GB",
  "1080p · about 2.1 GB"), and the free space on the device. The last choice is remembered, and
  Settings holds the default.
- **The button follows the download**: Download → Waiting → "Downloading 42 %" (its menu: Pause,
  Cancel) → Downloaded (its menu: Delete download). A downloaded card gets a small mark on its poster.
- **A Downloads page**, in the rail, shown once anything is downloaded or waiting:
  - **In progress**: each item with its bar, speed and time left; Pause, Resume, Cancel; why it waits
    ("Waiting for Wi-Fi", "Paused: storage almost full", "Sign in to continue").
  - **Downloaded**: films, then series by season, each with its size and resume point.
  - A storage line: "12.4 GB of downloads · 38 GB free on this phone".
  - **Delete watched**: removes every download marked watched.
- **A notification** while anything downloads: "Downloading 2 of 5 · Harbour Lights · S1:E3 · 42 %",
  with Pause. Tapping it opens the Downloads page.
- **Offline.** When the server cannot be reached at launch (`Network` or `Timeout`, not a refused
  token) and this account has downloads, Aperture opens on Downloads, not the sign-in form, with a
  strip: "Offline · showing your downloads · Retry". Home, the libraries, Search and the request
  server's pages are hidden until the server answers. It looks again on Retry, on a network change
  and every minute while the app is open; when the server answers, the whole app comes back and the
  watch progress made offline is sent (§6).
- **Online, a downloaded item plays from the file**: it starts at once, costs the server nothing, and
  works on bad Wi-Fi. It reports to the server as any playback does. The title strip says
  "Downloaded" where it says "Transcoding" today.

## 3. Getting the file from the server

Two kinds of download.

**The original file.** `GET /Items/{id}/Download` sends the file as the server keeps it: every audio
and subtitle track, the chapters, the full picture. It is served with byte ranges, so a broken
download continues where it stopped (`Range`, with `If-Range` on the ETag so a file replaced on the
server starts again instead of being spliced). The size is known before it starts
(`MediaSourceInfo.Size`). It needs the user's **Allow media downloading** permission
(`UserPolicy.EnableContentDownloading`); without it the Original choice is not offered, and a user
with neither permission sees no Download button at all, with a line in Settings saying why.

**A smaller copy, made by the server.** The same request the Quality setting already makes for
streaming (`PlaybackInfo` with a profile that can direct-play nothing, so the server re-encodes),
at a fixed size:

| Choice | Video | Size, about |
|---|---|---|
| 1080p | 8 Mbps | 3.6 GB an hour |
| 720p | 4 Mbps | 1.8 GB an hour |
| 480p | 1.5 Mbps | 0.7 GB an hour |

- **Fetched as HLS segments, joined into one file.** Jellyfin's HLS playlist lists every segment
  before the first is made (it ends with `#EXT-X-ENDLIST`), so progress is exact and a broken
  download continues at the segment it stopped at. The other way, one progressive stream, has no
  length and no byte ranges: any dropped connection starts the film again, and the bar can only
  guess. At the end, `DELETE /Videos/ActiveEncodings` tells the server to stop the transcode.
- **Codec.** H.264, which every server can make, in MPEG-TS segments that join into a valid `.ts`.
  HEVC (about 40 % smaller at the same quality) where the server's administrator allows HEVC encoding:
  the profile asks for `hevc,h264` and the server picks; HEVC comes in fMP4 segments, joined after
  their init segment. Audio: one track, stereo AAC, in the preferred audio language from Settings,
  else the file's default.
- **Speed** is the server's encoder. The lab server's Intel QSV made 3-second segments in about
  0.2 s (2026-11-26), about 15 times real time: a two-hour film in about 8 minutes.
- It needs the user's transcoding permission (`EnableVideoPlaybackTranscoding`).

**Subtitles.** Text subtitles (SRT, ASS, WebVTT, embedded or in a file beside the video on the
server) are saved as files beside the download: `/Videos/{id}/{sourceId}/Subtitles/{index}/Stream.ass`
for ASS, `.srt` for the rest. An original carries its embedded tracks already, so only the server's
separate files are fetched for it. Picture subtitles (PGS, VobSub) cannot become text: for a smaller
copy, the sheet offers to burn one in; otherwise the copy has none.

- **HultUI.Media needs external subtitle files** on `MediaSource` (mpv's `sub-files`), a small
  framework addition. Streaming gains from it too: a server's separate subtitle files do not show in
  Aperture today.

**Artwork and the item's details** are saved with the download: the poster, the backdrop, an
episode's still (at the sizes this device draws), and a JSON record of what the pages show (title,
overview, year, runtime, series, season and episode numbers, chapters, the file's tracks). The
poster cache learns to read `file://` addresses. Trickplay stills are left out of the first version:
the scrubber works without them, as it does on a server that has not made them.

## 4. Where the files go

- **Android: the app's own storage** (`getExternalFilesDirs(DIRECTORY_MOVIES)`). It needs no
  permission, other apps cannot read it (Android 11 and later), and uninstalling Aperture removes it.
  A `.nomedia` file keeps the gallery out.
- **A memory card**: when the device has a second volume (the Galaxy Tab S4's microSD), Settings →
  Downloads → Storage offers "This device" or "SD card", each with its free space. New downloads go
  to the chosen one; existing downloads stay where they are.
- **Layout**, per server and user, so two accounts never mix:

  ```
  <root>/<serverId>/<userId>/downloads.json        what is downloaded and what waits, in order
  <root>/<serverId>/<userId>/<itemId>/item.json    the item's details
                                     /video.mkv   (or .mp4, .ts: the file's own type)
                                     /video.mkv.part + resume.json while it downloads
                                     /subs/3.eng.srt
                                     /poster.jpg, backdrop.jpg, still.jpg
  ```
- **Free space** is checked before a download starts (its size plus 500 MB) and while it runs: with
  1 GB left the queue pauses and says why.
- **Signing out** keeps the downloads but hides them until that account signs in again; the sign-out
  confirmation offers "Also delete 14 downloads (38 GB)".

## 5. Downloading in the background (Android)

The engine (`Aperture.Core`, `HttpClient`, no Android types):
- One download at a time, in queue order. The queue survives a restart (`downloads.json`).
- A failure is retried after 5 s, 30 s and 2 minutes, then waits for the network to change.
- A 401 stops the queue: "Sign in to continue downloads".
- **Wi-Fi only**, on by default: the queue waits on a metered network.

Android keeps the process alive with a **foreground service** (type `dataSync`) while the queue has
work, showing the notification above. The rules it has to follow:
- **Android 14 and later** require the service type and the `FOREGROUND_SERVICE_DATA_SYNC`
  permission in the manifest.
- **Android 13 and later** ask the viewer for permission to show notifications, at the first
  download. Refused, the downloads still run, with no notification (the service is listed only in
  the system's task manager).
- **Android 15 and later** allow a `dataSync` service 6 hours a day. At the limit Android calls
  `onTimeout`; the queue pauses and the notification says "Paused · open Aperture to continue". On
  home Wi-Fi six hours is hundreds of gigabytes. Android 14's user-initiated transfer jobs have no
  such limit and are the later fix if it is ever reached.
- **A reboot** does not restart the queue: Android 15 forbids starting a `dataSync` service at boot.
  It continues when Aperture next opens.
- **Swiping Aperture away** from the recent apps keeps the downloads running: the service holds the
  process. Opening Aperture after that restarts the process, because SDL refuses a second activity
  in one process (the relaunch trap PR #28 fixed for the other paths). The queue continues from the
  partial file; at most one segment or a few seconds of bytes is fetched twice.

**Considered instead: Android's own DownloadManager** (§10, choice 2). It runs in a system process,
so it survives everything without a service and without the notification permission. Against it:
- no public Pause;
- a smaller copy would have to be one progressive stream (§3), which starts again from zero after
  any dropped connection and shows no real progress;
- the session token would be stored in the system's download database;
- the desktop would need a second engine;
- none of it can be tested off a device.

## 6. Watch progress made offline

- Offline playback keeps the position as online playback reports it: every 10 seconds, on pause and
  on stop. Past 90 % it counts as watched, Jellyfin's own default.
- **When the server answers again**, each item watched offline is compared with the server's own
  record. If the server's "last played" is newer (it was watched elsewhere since), the server's
  stands. Otherwise Aperture sends the position, the watched mark and the time it was watched
  (`POST /UserItems/{id}/UserData`). Continue watching and the resume point on every other device
  then agree.
- The downloads list shows the local resume point offline and the server's online.

## 7. Inside the app

- **`Aperture.Core/Downloads/`**:
  - `DownloadCatalog`: the JSON records.
  - `Downloader`: the queue and the engine, behind `IDownloadPlatform` (storage roots, free space,
    whether the network is metered, keep-alive start and stop, notification text).
  - `OfflineProgress`: progress waiting to be sent, and the sync of §6.
  - `DownloadedLibrary : IMediaLibrary` over the catalogue: libraries, items, `file://` images, a
    playback target that is the file, progress reports into `OfflineProgress`. The item page, the
    player and the lists run on it offline unchanged, as they run on the demo library today.
- **`IMediaLibrary` grows** a download description for an item at a quality (URLs, size, subtitle
  files), the user's two permissions, and a user-data write for §6.
- **The app**: the button and its states, card menus and marks, the quality sheet, the Downloads
  page, Settings → Downloads (default quality, Wi-Fi only, storage, delete watched), and the offline
  start in the sign-in path.
- **`Aperture.Android`**: `DownloadService` (the foreground service, its notification channel and
  `onTimeout`), the platform half (storage volumes, `StatFs`, `ConnectivityManager`), the manifest
  permissions (`FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_DATA_SYNC`, `POST_NOTIFICATIONS`,
  `ACCESS_NETWORK_STATE`), and the TV check.
- **HultUI.Media**: external subtitle files on `MediaSource` (§3).

## 8. Testing

- **Unit tests on Windows**, the engine against a fake HTTP handler:
  - a download continues at its byte offset after a cut;
  - a changed ETag starts it again;
  - a segment download continues at its segment;
  - a 401 stops the queue;
  - full storage pauses it;
  - Cancel deletes the partial file;
  - the catalogue survives a restart;
  - the §6 rule picks the right side;
  - `DownloadedLibrary` plays the file.
- **Live tests** (skipped without `APERTURE_LIVE_SERVER`), against the lab server:
  - an original download, cut halfway, continues with a 206;
  - a smaller copy of a short item downloads end to end and plays through mpv. This one makes the
    server transcode while it runs.
- **Headless app tests**: the button's states, the Downloads page, the offline start.
- **On the S25 and the Tab S4**:
  - a download with the screen off, then swiped away;
  - aeroplane mode: launch, play, seek, subtitles;
  - back online: progress reaches the server;
  - the Tab S4's SD card.

**To prove first, before relying on them:**
- the range support of `/Items/{id}/Download` on the lab server;
- what the server does with a smaller copy downloading while a film streams to the same device. If
  it stops one, the queue pauses while a film plays.

## 9. Slices, once the choices are made

1. **Originals, offline play.** The catalogue, the engine with originals, the Android service, the
   button on film and episode pages, the Downloads page, the offline start, progress sync.
2. **Smaller copies.** HLS segments, subtitle files, external subtitles in HultUI.Media, the quality
   sheet.
3. **Seasons and storage.** Download season, the SD card choice, card marks, Delete watched, the
   device checks of §8.

Each slice is a pull request, merged when CI is green and the device check passes.

## 10. Choices for the user

1. **Quality.** *Recommended: the original or a smaller copy, chosen per download.* Or originals
   only: the least work, but a 1080p film is 4–15 GB and a 4K one 40 GB or more. Or smaller copies
   only.
2. **Background downloading.** *Recommended: Aperture's own engine with a foreground service* (§5):
   pause, resumable smaller copies, exact progress, tested on Windows, ready for the desktop. Or
   Android's DownloadManager: less code, nothing to keep alive, but no pause and smaller copies that
   restart from zero. Or downloading only while Aperture is open.
3. **What the first version downloads.** *Recommended: what the viewer picks* (a film, an episode,
   a season's unwatched episodes). Or that plus automatic downloads: keep the next N unwatched
   episodes of chosen series downloaded on Wi-Fi, and delete each once watched.
4. **Which devices.** *Recommended: phones and tablets now*, as asked; the desktop later is mostly
   its storage folder and a Downloads page that already exists. Or Windows and Linux too, in the
   same slices.

Defaults taken without asking, each easy to change:
- Wi-Fi only is on.
- Downloads stay until deleted: nothing is deleted after watching.
- A television shows no downloads.
- Signing out keeps the downloads, hidden, and offers to delete them.
- One download at a time.
