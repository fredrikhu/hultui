# Offline downloads in Aperture — design note

**Status (2026-12-07): agreed. The user took the four recommendations of §9 and added two things:
downloading over mobile data as an option (§4), and downloads on the desktop too, for a laptop
(§3, §4). Slices 1 to 3 (§8) are merged; slices 4 and 5 are built.**

Aperture plays only while it can reach the Jellyfin server. On a plane, a train or anywhere the
server is out of reach it plays nothing. A launch that cannot reach the server lands on the sign-in
form with "Can't reach jellyfin.home". This note adds downloads: pick a film, an episode or a whole
season, download it from the server, and play it later with no network, through the same mpv
player.

Phones, tablets and the desktop. **The Android TV build shows no download control**: a television
stays at home with its server.

## 1. The shape

- **`Aperture.Core/Downloads/`**, plain .NET with no Android types, so the headless tests cover it on
  Windows:
  - `DownloadCatalog`: what is downloaded and what waits, one JSON record per item.
  - `DownloadQueue`: the order, each item's state (§7), the engine that fetches with `HttpClient`,
    and retries.
  - `ProgressStore`: watch progress made offline, and the sync of §6.
  - `DownloadedLibrary : IMediaLibrary` over the catalogue. It serves the libraries, the items, the
    artwork as `file://` addresses, and a playback target that is the file, and it takes progress
    reports into the `ProgressStore`. The item page and the player run on it offline unchanged, as
    they run on the demo library today.
- **`IDownloadPlatform`**, what the queue asks of the device: the storage folders and their free
  space, whether the network is metered, keeping the process alive while work waits, and the
  notification's text.
- **`Aperture.Android`** implements it: the background service (§4), `StatFs`,
  `ConnectivityManager`, the notification channel and the manifest's permissions.
- **The desktop app** implements it too: a folder, `DriveInfo`, Windows' network cost, and keeping
  the machine awake while bytes move (§3, §4).
- **No platform, no controls.** `ApertureApp` takes an `IDownloadPlatform?`. It is null on a TV
  (Android's `android.software.leanback` feature), and with null no download button, menu item,
  page or setting is built.
- **`IMediaLibrary` grows** three things: what a download of an item is (URLs, size, tracks,
  subtitle files), whether the user may download (§2), and a write of an item's user data (§6).
- **HultUI.Media** gains external subtitle files on `MediaSource` (`WithSubtitles`; mpv's
  `sub-add` as the file loads, §2; docs/MEDIA.md).

## 2. What is downloaded

**The original file.** `GET /Items/{id}/Download` sends the file as the server keeps it: every audio
track, every embedded subtitle track, the chapters, the full picture. It is served with byte ranges,
so a broken download continues where it stopped (`Range`, with `If-Range` on the ETag, so a file
replaced on the server starts again rather than being spliced). Its size is known before it starts
(`MediaSourceInfo.Size`). It needs the user's **Allow media downloading** permission
(`UserPolicy.EnableContentDownloading`).

**A smaller copy, made by the server.** Aperture already asks for one when Settings caps streaming
quality: `PlaybackInfo` with a profile that can play nothing directly, so the server re-encodes. A
download asks the same at a fixed size:

| Choice | Video | Size, about |
|---|---|---|
| 1080p | 8 Mbps | 3.6 GB an hour |
| 720p | 4 Mbps | 1.8 GB an hour |
| 480p | 1.5 Mbps | 0.7 GB an hour |

- **It is fetched as HLS segments and joined into one file.** Jellyfin's playlist lists every segment
  before the first is made, so the progress is exact and a broken download continues at the segment
  it stopped at. One progressive stream, the other way, has no length and no byte ranges: a dropped
  connection starts the film again, and the bar can only guess. At the end,
  `DELETE /Videos/ActiveEncodings` stops the server's transcode.
- **Video:** H.264 in MPEG-TS segments, which join into a valid `.ts` and which every server can
  make. Where the server's administrator allows HEVC encoding, the profile asks for `hevc,h264` and
  the server picks: HEVC is about 40 % smaller at the same quality, in fMP4 segments joined after
  their init segment.
- **Audio:** one track, because a Jellyfin transcode carries one. Before the download starts, the
  sheet picks it: the preferred audio language from Settings, else the file's default. Stereo AAC.
- **Speed** is set by the server's encoder. The lab server's Intel QSV made 3-second segments in about
  0.2 s (2026-11-26), about 15 times real time, so a two-hour film takes about 8 minutes.
- It needs the user's transcoding permission (`EnableVideoPlaybackTranscoding`).

As built (slice 4):
- **The request:** `PlaybackInfo` with direct play, direct stream and stream copies off, a profile
  of H.264 and stereo AAC in MPEG-TS HLS segments, Width and Height conditions at the copy's size
  (1920×1080, 1280×720, 854×480, so a wide film keeps its shape), the copy's bitrate plus 192 kbps
  of sound, the chosen audio track, and `SubtitleStreamIndex` either the picture subtitle to burn in
  (with `Encode` for the picture formats) or -1. Text formats are `Drop`: they are saved as files.
- **The playlists:** the master's first variant, then its media playlist, which must end with
  `#EXT-X-ENDLIST`; encrypted, byte-range and other-host segments are refused. An `#EXT-X-MAP` init
  segment is joined first, into `video.mp4`; MPEG-TS joins into `video.ts`.
- **Resume:** after each segment the record keeps `SegmentsDone` and the file's length then
  (`SegmentBytes`), saved every 5 seconds after the file is flushed. A copy that continues asks the
  server again (a new transcode, a new play session), cuts the file back to `SegmentBytes` and asks
  for the next segment. If the new playlist lists a different number of segments, it starts over.
- **Errors:** a segment the server cannot find is one whose transcode was stopped under it, and is
  retried as a dropped connection is; 401 waits for a sign-in; 403 fails.
- **The size** is the bitrate's guess until three segments are in, then what they weigh, scaled to
  the playlist. The bar is the segments joined, which is exact.
- **The end:** `DELETE /Videos/ActiveEncodings?deviceId=…&playSessionId=…`, sent whether the copy
  finished, paused or failed, best effort with its own timeout.
- **Not yet:** HEVC. The profile asks for H.264 only, until a live check shows what the lab server
  makes when HEVC encoding is allowed (fMP4 segments, which the join already handles).

**Subtitles.** The server's external subtitle streams (a `.srt` or `.ass` file beside the video on
the server) are saved as files beside the download, from
`/Videos/{id}/{sourceId}/Subtitles/{index}/Stream.{ass|srt}`. An original carries its embedded
tracks already. A smaller copy gets its embedded text tracks the same way. Picture subtitles (PGS,
VobSub) cannot become text: the sheet offers to burn one into a smaller copy, and without that the
copy has none. mpv loads the files as tracks, so the player's subtitle menu lists them with the rest.
Streaming gains too: a server's external subtitle files do not show in Aperture today.

As built (slice 3):
- **Which:** the item's first media source's streams that are subtitles, external and text
  (`IsExternal`, `IsTextSubtitleStream`). ASS stays ASS; anything else is asked for as SubRip.
- **Their names:** the stream's own title, "Forced" and "SDH" as they apply, else "External", which
  tells one from an embedded track in the same language.
- **The download** saves them before the video, as `subs/{index}.{language}.{srt|ass}` in the item's
  folder (`und` with no language), with the session's header. A 4xx leaves one out and the film is
  whole without it; a dropped connection retries as the video does. One saved is not fetched again
  when the video continues. `downloads.json` lists them; Delete takes the folder with them.
- **Streaming** a direct play gets them as URLs carrying the key, as the stream's own address does.
  A transcode gets none: its clock can start at the resume point, and the files' times are the
  original's.

**Artwork and details.** The download also saves:
- the poster, the backdrop and an episode's still, at the sizes this device draws;
- what the pages show, in the item's record in `downloads.json`: title, overview, year, runtime,
  the series, season and episode numbers, the chapters and the file's tracks.

The poster cache learns to read `file://` addresses. Trickplay stills are left out: the scrubber
works without them, as it does on a server that has not made them.

**Permissions.** A user with neither permission sees no download control at all, and Settings →
Downloads says why. A user with one of the two is offered only that kind.

## 3. Where the files go

**On Android:**
- **The app's own storage:** `GetExternalFilesDirs(Environment.DirectoryMovies)`. It needs no storage
  permission, other apps cannot read it (Android 11 and later), and uninstalling Aperture removes it.
  A `.nomedia` file keeps the gallery out.
- **A memory card.** `GetExternalFilesDirs` lists a second volume when there is one (a Galaxy Tab S4
  takes a microSD card). Settings → Downloads → Storage then offers "This device" or "SD card", each
  with its free space. New downloads go to the chosen one, and existing ones stay where they are.

**On the desktop:**
- **A folder in the user's data:** `%LOCALAPPDATA%\Aperture\Downloads` on Windows,
  `$XDG_DATA_HOME/Aperture/Downloads` (else `~/.local/share/Aperture/Downloads`) on Linux. It needs
  no permission and is not mixed with the user's own videos.
- **Another folder or drive.** Settings → Downloads → Storage shows the folder with its free space
  and **Change…**, which opens the system's folder picker. New downloads go to the new folder, and
  existing ones stay where they are, as with a memory card.

**On both:**
- **The space** shows in three places: on the Downloads page ("12.4 GB of downloads · 38 GB free"),
  in the sheet before a download, and in Settings. It is checked before a download starts (its size
  plus 500 MB) and while it runs: with 1 GB left the queue pauses and says why.
- **Layout.** Each server and user has its own folder, so two accounts never mix:

  ```
  <root>/<serverId>/<userId>/downloads.json      the queue and the catalogue, in order, with
                                                 each item's details and resume validator
  <root>/<serverId>/<userId>/progress.json       watch progress not yet sent (§6)
  <root>/<serverId>/<userId>/<itemId>/video.mkv  (or .mp4 or .ts: the file's own type)
                                     /video.mkv.part while it downloads
                                     /subs/3.eng.srt
                                     /poster.jpg (an episode's still), backdrop.jpg
  ```
- **Signing out** keeps the downloads but hides them until that account signs in again. The sign-out
  confirmation offers "Also delete 14 downloads (38 GB)".

As built (slice 5):
- **One setting**, `DownloadFolder`: the root new downloads go under; null for the device's own.
  Each record carries its own `Root` (null for the default), so a download stays where it was made
  when the setting changes, and the catalogue (`downloads.json`, `progress.json`) stays in the
  account's folder under the default root. The account's folder under any root is
  `<root>/<serverId>/<userId>`.
- **On Android** the platform lists its volumes (`Storages`): the device's own first, then each
  other mounted one, "SD card" when removable. Settings → Downloads → Storage is a chip with each and
  its free space, shown only with two or more. A chosen card that is gone sends new downloads to the
  device's own; one already queued for it fails with "The storage it goes to is not there", and
  Retry finds it back.
- **On the desktop** Settings → Downloads shows the folder, **Change…** (the window's folder dialog)
  and, once changed, **Use the default folder**. A folder Aperture cannot write to is refused with a
  message.
- **The space** shown in the sheet and on the Downloads page is where new downloads go; the free
  check while a download runs is on its own folder.
- **Signing out** with downloads asks first: Cancel, **Sign out and delete them** or **Sign out**
  (which keeps them, hidden). With none it signs out at once, as before.

## 4. Downloading in the background

**The queue**, in `Aperture.Core`:
- **Order:** one download at a time, in queue order. The queue survives a restart (`downloads.json`).
- **Retries:** a failure is retried after 5 s, 30 s and 2 minutes, then waits for the network to
  change.
- **Resume:** a dropped original continues with `Range` from the bytes on disk. A smaller copy
  continues at its next segment.
- **Mobile data:** off by default. On a metered network (mobile data, or a phone's hotspot) the
  queue waits and says "Waiting for Wi-Fi". Two ways past it:
  - Settings → Downloads → **Download on mobile data** lets every download use it.
  - A waiting download's menu has **Download now on mobile data**, for that one item, and its row on
    the Downloads page has **Use mobile data**.

  The phone also signs in from outside the home over https, so this matters. The queue looks again
  every 30 s while it waits for Wi-Fi, as a network can turn unmetered without a word. A download
  that is running stops where it is when the network turns metered, or when the setting is turned
  off, unless that item was let use mobile data; it continues with `Range` once it may.
- **A 401** stops the queue: "Sign in to continue downloads".

**On the desktop** the queue runs while Aperture is open:
- **Sleep:** while bytes move, Windows is asked to stay awake (a power request,
  `PowerCreateRequest` with `PowerRequestSystemRequired`; not `SetThreadExecutionState`, which holds
  per thread while the queue's work hops between pool threads), so an idle laptop does not sleep
  halfway. Closing the lid still sleeps it; the download continues with `Range` after waking.
- **Metered networks:** Windows says whether the connection is metered (the Network List Manager's
  `INetworkCostManager::GetCost`, called through its vtable so the trimmed build needs no COM
  interop): fixed, variable, over the data limit or roaming count as metered. The answer is kept for
  2 s. Linux counts every network as unmetered in the first version.
- **Closing Aperture** while a download runs asks "1 download is running. Quit anyway? It continues
  when Aperture next opens."
- **No notification:** the Downloads page and the button show the progress.

**On Android, three ways to keep it running** with the screen off and Aperture in the background
(§9, choice 2):

| | Foreground service (recommended) | WorkManager | DownloadManager |
|---|---|---|---|
| Who downloads | Aperture's queue, in Aperture's process | Aperture's queue, in a worker | Android's download process |
| Pause | yes | yes | no public API |
| A smaller copy (§2) | segments, resumable | segments, resumable | one stream: a drop starts it again, progress is a guess |
| Notification | Aperture's own, with Pause | Aperture's own | Android's, per file |
| After the process dies | continues when Aperture next opens | WorkManager restarts it, except that Android 12+ refuses to start the service again from the background | continues by itself |
| After a reboot | when Aperture next opens | the same refusal | continues by itself |
| What it adds | one `Service` class | AndroidX Work and its Kotlin libraries, in the APK and the trimmed build | nothing |
| The session token | in memory | in memory | stored in Android's download database |
| Tested on Windows | the queue, all of it | the queue, all of it | none of it |

The **foreground service** was chosen. It needs the least new machinery. The queue is the same
code the headless tests run. And Aperture needs such a service anyway for the wish recorded in plan
20, sound with the screen locked. What it has to follow:
- **The service type:** `dataSync`. Android 14 and later require the type and the
  `FOREGROUND_SERVICE_DATA_SYNC` permission.
- **The notification:** the item's title ("Series · S1:E3" for an episode), then "Downloading · 42 %
  · 2 more waiting", with Pause. A tap opens the Downloads page. Android 13 and later ask the viewer
  for notification permission at the first download. Refused, the downloads still run, without the
  notification. Its wording lives in `DownloadNotice` (Aperture.Core), tested on Windows.
- **When the service runs:** while something downloads, between two items, and while the queue
  waits for Wi-Fi or for the network, as those end by themselves. It stops when nothing waits, and
  when only the viewer can end the wait (sign in, make room, or open Aperture after the daily limit
  below); it then leaves a plain notification as its last word ("Sign in to continue downloads").
  Android 12 and later refuse to start it from the background: the refusal is logged, the queue
  still runs while the process does, and the service starts at the next word said while Aperture is
  in front. The queue says "held" at once when it is suspended, so the daily limit below does not
  provoke such a start.
- **Screen off:** a partial wake lock and a Wi-Fi lock are held while bytes move, and let go between
  items and while the queue waits.
- **Android 15 and later** allow a `dataSync` service 6 hours a day, counted while Aperture is in
  the background. At the limit Android calls `onTimeout`: the whole queue holds where it is
  (`DownloadWait.Suspended`), the service stops, and the notification says "Downloads paused · 1
  download waiting · open Aperture to continue". Opening Aperture lets go of the hold. On home Wi-Fi
  six hours is hundreds of gigabytes. Android 14's user-initiated transfer jobs have no such limit,
  and are the fix if it is ever reached.
- **A reboot** does not restart the queue: Android 15 refuses a `dataSync` start at boot. The queue
  continues when Aperture next opens.
- **Swiping Aperture away** from the recent apps keeps the downloads running. When the activity
  ends with work left, the app hands the queue and the library it downloads from on
  (`DownloadHandoff`) instead of closing them, and the service holds the process; the queue is
  closed once nothing is left to do. Opening Aperture after that restarts the process, because SDL
  refuses a second activity in one process (`docs/ANDROID.md`, the relaunch trap). The queue
  continues from the partial file with `Range` and `If-Range`, so at most a few seconds of bytes are
  fetched twice.
- **The TV** (`UiModeManager` says television) gets no download platform, so no control is built.
- **Debug extras** for the emulator: `-e demoserver http://10.0.2.2:8765` points the demo library's
  downloads at a local range server, and `-e tv 1` builds the TV's app on a phone. Both need
  `am start -S`.

## 5. Offline start

- When the stored session cannot reach its server at launch (`Network` or `Timeout`, not a refused
  token), and that account has downloads, Aperture opens on the **Downloads page**, not the sign-in
  form. A strip says "Offline · showing your downloads", with **Retry**.
- **The rail hides** Home, the libraries, Favourites, Search and the request server's pages until the
  server answers. Settings stays.
- **The server is tried again** on Retry, on a network change, and once a minute while the app is
  open. When it answers, the whole app comes back and the watch progress made offline is sent (§6).
- **The desktop** does the same: the same strip, the same rail, the same retries.
- **A downloaded item plays from the file even online.** It starts at once, costs the server
  nothing, and works on bad Wi-Fi. Online it reports to the server as any playback does. The title
  strip says "Downloaded" where it says "Transcoding" today.
  - As built: the server hears of a direct play, under a session id Aperture makes. The stop is kept
    as an offline watch first (§6) and let go once the server has heard of it, so a server out of
    reach, or a window closed before it answered, loses nothing: the next sync sends it.
  - A file that will not open (damaged, or a codec the device lacks) is streamed instead, once, as
    a transcode that will not open is played as the original.

## 6. Watch progress offline

- **Kept locally:** offline playback records the position as online playback reports it, every
  10 seconds, on pause and on stop, into `progress.json`, with the time it was watched. Past 90 % it
  counts as watched, which is Jellyfin's own default.
- **Sent when the server is back.** Each item watched offline is compared with the server's own
  record (`UserData.LastPlayedDate`). If the server's is newer, it was watched elsewhere since, and
  the server's stands. Otherwise Aperture writes the position, the watched mark and the time
  (`POST /UserItems/{id}/UserData`). Continue watching, and the resume point on every other device,
  then agree.
- **Both changed:** the later watch wins (§9, choice 3).
- **A failed play writes nothing.** A file that fails to open must not report "stopped at 0:00": on
  the user's server that cleared a resume point once (plan 20). The rule already in the player
  applies to the offline path.
- **As built (slice 3):** `ProgressSync` runs each time a server is attached: a start online, a
  sign-in, the server coming back. One round at a time, oldest watch first:
  - an item the server no longer has is let go;
  - a server out of reach, or one that refuses, ends the round, and the rest wait for the next;
  - a record made while the server was being told of an earlier one stays, for the next round.

  Whichever side wins, the download's saved watch state follows it, so the pages agree the next
  time they are offline. The write is `IMediaLibrary.WriteUserDataAsync`; a library that cannot write
  refuses, and the records wait.

## 7. The screens

**The Download button** sits in the item page's verb row, after Play, on a film and on an episode. A
season's page has **Download season**: every episode of the season, skipping those already
downloaded. A card's menu has **Download** too. There is no series-wide button: a whole series is too
big to start by accident.

| State | The button | Its menu |
|---|---|---|
| none | Download | |
| queued | Waiting · 2nd in line | Cancel |
| running | Downloading · 42 % (and a thin bar) | Pause, Cancel |
| paused | Paused · 42 % | Resume, Cancel |
| done | Downloaded | Play, Delete download |
| failed | Download failed: why | Retry, Remove |

A season's button reads "3 of 10 downloaded", and its menu has Cancel and "Delete the season's
downloads". A downloaded card gets a small mark on its poster.

**The sheet** before a download: the kind and quality (§2) with each choice's size, the audio track
for a smaller copy, and the free space. The last choice is remembered, and Settings → Downloads holds
the default.

As built (slice 4): a dialog opened by the page's Download and by a card's "Download…".
- **The kinds** are rows, each with its size: "Original" with the server's, the copies with "about"
  and the bitrate's guess. A copy taller or wider than the file is not offered (a 1920×800 film
  counts as 1080p). A user with only one permission sees only that kind; with neither, there is no
  Download at all, and Settings → Downloads says why.
- **For a copy,** chips for the audio track (when there are two or more) and for a picture subtitle
  to burn in (when there is one), each with its menu. The audio starts on Settings' preferred
  language, else the file's default.
- **The space line** says what is free; if the chosen kind would not fit, it says so and Download
  is off.
- **One setting** (`DownloadQuality`) is both the default and the remembered choice: the sheet opens
  on it, and Download saves what was chosen. Settings → Downloads → Quality sets it.
- The Downloads page's rows and the page's button name a copy's size ("Downloaded · 720p · 2.1 GB").

As built (slice 5):
- **Download season** is on a season's page while none of its episodes is downloaded or on its way.
  It opens the same sheet for the episodes, titled with the season and "{series} · 10 episodes", with
  their sizes added up (one query for them all on Jellyfin). Download queues them in the page's
  order.
- **A season's copies** carry one choice for all: the quality, and the audio track by its language
  (`AudioLanguage`), found in each episode as its copy starts, else that episode's default. Nothing
  is burned in: one episode's picture subtitle is not the next one's.
- **Then the button reads** "3 of 10 downloaded", or "Downloading · 3 of 10" while any is on its
  way. Its menu has "Download the other 7…" (the sheet for those), "Cancel the season's downloads"
  and "Delete the season's downloads", which asks first with the count and size.
- **The mark** on a downloaded card is a small download tick in the artwork's top-left corner, on
  cards 100 px wide and up, and its accessible name ends ", downloaded". Episode rows on a season's
  page say it too.
- **Delete watched** sits under the Downloads page's "Downloaded" heading when any download is marked
  watched, and asks first with the count and size.

**The Downloads page**, in the rail once anything is downloaded or waiting:
- **In progress:** each item with its bar, speed and time left, and its state's verbs.
- **Downloaded:** films, then series by season, each with its size and resume point. A click or a
  tap plays, as on every card in Aperture; from the keyboard, Space plays and Enter opens the item.
- **The storage line**, and **Delete watched**, which removes every download marked watched.

**Touch, mouse, keyboard and D-pad** all work, by the rules the rest of Aperture already follows:
- The button is a button in the verb row, so Tab and the arrows reach it, and Enter, Space, a click
  or a tap presses it.
- Its menu opens with the Menu key, Shift+F10, a right-click or a long press.
- The Downloads page's rows are the page's walk cards: the arrows move between them, Space plays,
  Enter opens the item, and the menu holds the rest. Every verb is reachable without a pointer.
- Each state change is announced ("Downloaded", "Download failed: not enough space"), and the
  percentage is the button's value, read when asked, not spoken at every step.

## 8. Slices

Each slice is one pull request, merged on the user's word once CI is green. Slices that touch
Android are checked on the API 35 emulator (`hultui35`) and by the user on the Galaxy S25 and the
Galaxy Tab S4; desktop slices are checked in the running desktop app.

1. **One film or episode, played offline, on the desktop.** The catalogue, the queue with original
   files and Range resume, the desktop platform (folder, free space, staying awake, the quit
   question), the button on film and episode pages, the Downloads page with Play, Delete and the
   storage line, the offline start, and progress kept locally. Everything shared is built here.
2. **The same on Android.** The foreground service with its notification, the app's storage, mobile
   data (the setting and the per-item verb, on both platforms, with Windows' metered check), and the
   TV check that shows no control.
3. **Progress and subtitles.** The sync of §6, playing from the file online, and external subtitle
   files (HultUI.Media and the download).
4. **Smaller copies:** HLS segments, the sheet with quality and audio track, burned-in picture
   subtitles.
5. **Seasons and storage.** Download season, the card marks, Delete watched, the SD card and the
   desktop folder choice. Then the releases, `aperture-vX.Y.0` and `aperture-android-v1.1.0`, on the
   user's word.

## 9. Choices (decided 2026-12-07)

The user took each recommendation:
1. **What is downloaded:** the original or a smaller copy, chosen per download (§2).
2. **Downloading in the background:** a foreground service on Android (§4).
3. **When both sides changed:** the later watch wins (§6).
4. **After watching:** downloads stay until deleted, with Delete watched on the Downloads page.

The user added:
- **Mobile data** as an option: a setting, and a verb for one waiting item (§4).
- **The desktop**, for a laptop (§3, §4). Only the TV shows no control.

Defaults taken without asking, each easy to change:
- Mobile data is off.
- One download at a time.
- A season downloads every episode not already downloaded.
- Signing out keeps the downloads, hidden, and offers to delete them.

## 10. Testing

- **Headless, on Windows** (`tests/Aperture.Tests`), with the queue against a fake HTTP handler:
  - a download continues at its byte offset after a cut;
  - a changed ETag starts it again;
  - a smaller copy continues at its segment;
  - a 401 stops the queue;
  - full storage pauses it;
  - Cancel deletes the partial file;
  - the catalogue survives a restart;
  - the §6 rule picks the right side; a server out of reach keeps the records; an item gone from it
    is let go; a play of the file online is kept until the server has heard of it;
  - `DownloadedLibrary` plays the file, with its saved subtitle files;
  - the server's external text subtitles are saved beside the video; one it refuses is left out, a
    dropped one is fetched again;
  - a metered network holds the queue unless mobile data is allowed;
  - no control is built without a platform.

  App tests (the headless host) cover the button's states, the Downloads page by keyboard, the
  offline start, a watch made offline reaching the server when it comes back, a downloaded film
  playing from its file online with its subtitle file as a track, and a file that will not open
  streamed instead. HultUI.Media's backend tests load a subtitle file into the real libmpv.

  Slice 4 adds a fake HLS server (`SmallerCopyTests`): the playlists read and refused; the segments
  joined in order and the transcode stopped; a cut segment asked for again with a new transcode; a
  paused copy continued by a new queue at its next segment; a changed playlist started over; a lost
  segment retried; a refused copy failed. App tests cover the sheet: the kinds with their sizes,
  Escape, the audio and burn-in choices reaching the request, a copies-only user, too little room,
  and Settings' default.

  Slice 5 adds: new downloads under a chosen root, found there by a new catalogue and deleted from
  there; the default root not written; a storage that is gone failing the download; several items'
  choices added up, one missing failing them all. App tests cover a season downloaded as one choice
  in order, each episode asking for its own track in the chosen language; a season partly downloaded,
  its count, its menu downloading the rest and deleting all; cancelling a season on its way; the card
  marks and Delete watched; the desktop folder choice and its way back; a folder chosen earlier used
  by the next session; and the sign-out question, kept and deleted.
- **Live tests**, skipped without `APERTURE_LIVE_SERVER`; the key comes only from
  `APERTURE_API_KEY_FILE`:
  - an original download of a short item, cut halfway, continues with a 206;
  - a smaller copy downloads end to end and plays through mpv. This one makes the server transcode
    while it runs.

  The progress write of §6 is tested against a fake only: on the user's server every write moves a
  real resume point.
- **The emulator** (`hultui35`, API 35): a download with the screen off, then swiped away; aeroplane
  mode, then launch, play, seek and subtitles; back online, the progress is sent (to the fake path,
  or with the user's OK on one named item); the TV check, with leanback forced, shows no control.
  `scripts/android-smoke.ps1` gains one check: the offline start opens on Downloads (not yet added:
  the smoke script runs against the demo library, which has no server to fail).

  Slice 2 was checked there against a local range server that sends 1.5 MB/s: waiting for Wi-Fi on
  mobile data and the per-item verb; the setting; downloading with the screen off, the locks held
  and let go; swiped away and still downloading; relaunched, continuing with a 206; the
  notification's tap and Pause; the daily limit, shortened with
  `device_config put activity_manager data_sync_fgs_timeout_duration 20000`; the TV check; and the
  finished file's SHA-256 against the server's.
- **The desktop:** the running app (`/run-hultui-app`) downloads a short item from the lab server,
  is closed halfway and reopened, then plays it with the server unreachable.
- **The user's devices:** the S25 (Android 17, the server over https) and the Tab S4 (Android 10,
  the SD card).

**To prove first, before relying on them:**
- range support on `/Items/{id}/Download` from the lab server;
- what the server does with a smaller copy downloading while a film streams to the same device. If
  it stops one, the queue pauses while a film plays.
