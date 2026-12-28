# Aperture

A native Jellyfin client: your server's libraries as shelves of artwork, and the
framework's own video player behind the Play button. No browser, no Electron —
the same HultUI shell the other three apps are built from, with the picture
decoded by libmpv.

Two projects:

| Project | What it is |
|---|---|
| `Aperture.Core` | The server side: the connection, the session, and one `IMediaLibrary` the views talk to. Built on the official **Jellyfin.Sdk** (Kiota-generated), with Aperture's own vocabulary over it — no SDK type reaches a view. No UI reference. |
| `Aperture` | The app (HultUI + HultUI.Media): Home, a library grid, an item page, search, settings, and the player sheet. |

## The shape

```
Connect  ──►  Home ──► Library grid ──► Item page ──► Player (a sheet, not a view)
                │                          │
                └── Search, Settings ──────┘
```

- **Home** is Continue watching, Next up, new seasons of series you had watched through (below),
  your favourites, then what each library has added. Rows
  page sideways with two buttons rather than scrolling — a horizontal scroller
  nested in the page's vertical one is the framework's wheel-capture trap. A
  library's "Latest in" row that comes back full has "See all": the library itself,
  newest first and unfiltered, which is the very query the row is the first twelve of.
  Full Continue watching and Next up rows have one too, opening everything part-watched
  (as stills) or every series' next episode, and the favourites row's opens the Favourites
  page once there are more than its twelve.
  That order is a default: the menu in each row's heading moves it, hides it, or
  folds the two “what now” rows into one “Up next”. The choices are keyed by row
  in the settings file, and a hidden row is listed at the foot of the page with a
  button that brings it back.
- **The grid** is rows of posters through a `VirtualListElement`, so a library of
  thousands realizes only the rows on screen and only those ask for artwork.
  Paging follows the viewport: the row that scrolls in asks for the page that
  would hold it.
- **The player** is a sheet over whatever you were looking at, so stopping a film
  puts you back where you started it with the history intact.

## New seasons

A series you had watched through gets a card on Home's **New seasons** row when a season arrives
after you caught up: "Glass Harbour · Season 3 · 10 episodes · added 2 days ago". The card is the
new season's first episode, so it behaves as a Next up card does — Enter opens it, Space plays it —
and the row sits right after Continue watching and Next up, since it answers the same question.

- **Caught up** is judged per season from the server's own watched state for whoever is signed in,
  so watching on the television counts: every other numbered season fully watched, the new one not
  started. The specials and seasons with no number (extras folders, "Season Unknown") count neither
  way, so a series numbered straight through never qualifies.
- **New** means a season with at least one episode file that was not there at the last look.
  Season numbers are compared, not dates, so a re-scan that rewrites "date added" changes nothing;
  dates are used only at the very first look, when a season added in the last 14 days counts. A
  season numbered below one already watched — seasons 1–3 downloaded after season 5 was watched — is
  a gap filled in, not news.
- **It is said once**, as a toast — "Glass Harbour: Season 3 is in your library", with Play; several
  at once are one toast whose Show puts the cursor on the row. Not over a film (it waits for the
  player to close), not twice for a season you asked for (the request server's arrival toast has
  said it), and not at all while the row is hidden: hiding the row is how to stop hearing about it.
  The series' own page says "Season 3 is new · added 2 days ago" and marks the season's card, and
  Next up leaves out an episode the row is showing.
- **Out, but not in your library.** With a request server connected, and for someone allowed to
  ask for series, a series you are caught up on that is still running gets a card after the
  library's own — "Low Tide · Season 3 · 8 episodes · out 12 days ago", marked "Not in library" —
  for seasons that have aired, nobody has asked for, and are numbered above every season the request
  server knows the library has (so a gap below is not offered). Enter opens the series' page; the
  card's menu has **Request Season 3…**, which opens the season picker with just those seasons
  ticked, and the card leaves once they are asked for. It costs a call per such series, so it looks
  a minute and a half after the request server opens, every twelve hours and on F5, and says nothing
  as a toast: a season that is out has not arrived.
- **A card leaves** once an episode of its season is watched (or marked watched from the card), or
  the season leaves the library. **Dismiss** in the card's menu removes it for that season; **Clear
  all** in the row's menu, every card. **Stop watching … for new seasons** mutes the series for good
  — matched on its TMDB and TVDB ids too, so a library removed and added again (new Jellyfin ids)
  does not unmute it — and Settings lists the muted series, each with **Watch again**.
- **When it looks:** half a minute after the library opens, then every 30 minutes, and on F5 or
  after a film. A look is one small call — the 25 series with the newest "date episode added",
  without artwork — and one more per series that changed or has a card. The first look, and a
  change too wide for that one call (a re-scan), read every series and every season once instead,
  a thousand to a page.

What is kept, and where:

| | Where |
|---|---|
| Cards on the row, dismissed seasons, muted series | the settings file, per server and user |
| The seasons each series had at the last look | `season-watch-<server>-<user>.json` beside it — a cache: losing it makes the next look a first look |

## History and the keyboard

Every page you open goes into a history, kept the way a browser keeps one: **Back** is
Alt+←, Escape, Backspace or the mouse's back button, and **Forward** is Alt+→ or the
forward button. Opening a page drops whatever was ahead of you; Home is a page like any
other, so Back from it returns to where you were. Each page remembers where the cursor was,
so Back lands on the card you opened, and a page opened again from the rail starts where
you left it. The side buttons do nothing over a playing film.

Everything is reachable without a pointer:

| Keys | What they do |
|---|---|
| Tab, Shift+Tab | the title bar's account button, the rail, then the page's controls |
| Arrows, Home, End, Page Up/Down | walk the cards on a page, scrolling to the card; cards the arrows walk are one Tab stop between them |
| Up, Down on Home and Discover | the shelf above or below, onto the card under the cursor's on the page it shows; Left and Right run on into the next shelf |
| Enter | open the card under the cursor, or press the focused button |
| Space | play the card under the cursor (a series opens instead), or press the focused button |
| Menu key, Shift+F10 | the card's menu |
| 1, 2–9, 0, / | Home, the libraries in rail order, Favourites, Search |
| F5 | refresh |

An item's page hands its first verb (Play, Resume, Request) the keyboard as it opens, so
Enter on a card and Enter again plays it. Over a film the player's own keys apply, with
Escape, Space, F, C, Q and Page Up/Down as listed in `Shortcuts.cs`.

## Metadata

**Show metadata** is in the "…" beside a title's buttons and in a card's menu. It opens a page with what
the server knows of the item: titles, dates, ratings, studios and tags; its ids at IMDb, TMDB and the
rest, with links that open in the browser (web addresses only, and none on a TV); when it was added and
what is locked; and each file with its size, bitrate and tracks. The values can be selected and copied.
Where a file is on the server's disk is shown to its administrators.

**Refresh metadata…** is beside it, on that page, and in a library's bar for all of it. Only an
administrator sees it, as only an administrator may ask. The choices are Jellyfin's own:

| | What the server does |
|---|---|
| Scan for new and updated files | reads what has changed on disk |
| Search for missing metadata | asks the providers again and fills the gaps |
| Replace all metadata | asks them again and overwrites what is there, except what is locked |

With the last two, the images and the seek bar's previews can be replaced as well.

The server only says that it has queued a refresh, never that one is done. So Aperture looks at the item's
`Etag`, which moves when the item is saved, every 3 seconds for two minutes, and not while a film plays.
When it moves, the open page and the card are read again in place. A scan that finds nothing saves
nothing, so there is nothing to say of one. A whole library is not watched: it can take hours, and F5
shows how far it has come.

## Signing in

**Signing in** takes a password or a code. Quick Connect asks the server for a
six-character code, shows it, and polls on a timer until someone approves it on a
client that is already signed in — nothing secret is typed into this window, which
is what makes it the right door on a shared machine or a television.

The address is what people actually type. `jellyfin.home` is tried on port 80,
then **8096** — Jellyfin's own port, and the reason a bare hostname otherwise
answers "connection refused" on a stock install — then the same two over HTTPS.

What is kept, and where:

| | Where |
|---|---|
| Server address, id, user name, device id | `%APPDATA%\Aperture\settings.json` (XDG on Linux) |
| Access token | the OS credential store (Windows Credential Manager) |
| Password | nowhere — it is used for one request and dropped |

A machine with no credential store signs in each launch, and says so rather than
pretending it saved.

## Playback

Pressing Play asks the server how the item can be played (`/Items/{id}/PlaybackInfo`),
which is where a server decides to transcode, and hands the resulting URL to
`MediaPlayer`. Direct play streams the original file; a transcode is labelled as
such in the title strip, because the two feel identical until something stutters
and then it is the first question.

**Artwork is anonymous, scrubber sheets are not.** Jellyfin serves `/Items/{id}/Images/...`
without authentication, which is why the poster cache is a plain HTTP fetch; a trickplay
sheet is behind the session and this server answers `?api_key=` with **401**, so the cache
carries the session's `Authorization` header instead. Putting a token in a URL was the wrong
instinct anyway — URLs end up in logs and caches.

**Artwork is fetched at the size it is drawn.** A card asks for its box in device pixels —
layout size × the window's display scale, rounded up to a 25 % step — by the side that decides
a cover fit: `fillWidth` for a picture the card's shape or taller, `fillHeight` for one wider
than the card (an episode's 16:9 still on a 2:3 poster card), using the aspect ratio the server
reports. Never both: Jellyfin covers the box but rounds both sides up, and the spare pixel puts
the picture half a pixel off, which is soft at one to one. Asking for twice the layout width
whatever the scale held four times the pixels it drew at 100 %. When the window moves to a
monitor with another scale, the cards ask again at the new size; until each new picture lands
the old one stays up (soft, briefly), and once the downloads have all landed the old ones are
dropped (`PosterCache.Retire`).

The **heroes** across the top of an item page and a request title page follow the same rule.
Their box is the view beside the rail and follows the window, so they round the device pixels
up to a 128-pixel step: a window dragged wider asks again only when it passes a step, which is
before the picture has fewer pixels than the screen, rather than at every width on the way (that
fetched a picture per frame and kept them all). The picture on screen stays up until the new
size lands, then goes (`PosterCache.Retire(Uri)`). A request title page asks TMDB for `w1920`
above 1,280 device pixels: not a size TMDB's configuration lists, but one its image server serves,
and never the 4K original. A hero covers a box never taller than 420 layout units, so the cache
keeps only the middle rows such a box can show, with a step's margin (`HeroRowsPerColumn`): at
150 % in a 1,440-wide window a 2,176 by 1,224 backdrop keeps 718 rows, 6.0 MB instead of 10.2, and
in a window filling a 4K monitor 10 MB instead of 32, whatever the picture's shape (a film with no
backdrop shows its 2:3 poster). The app keeps the heroes of the page on screen and the one behind it
for Back, and up to two more while all of them fit 12 MB of pixels: the cache bounds pictures by
count, and a hero is held twice, its pixels and its texture on the GPU. A hero let go is dropped at
once (`PosterCache.Drop`), and fetched again if its page comes back.

**Skip intro.** As an intro, a recap, an advert, the credits or a preview starts, a button to skip it stands
over the picture for eight seconds, and after that for as long as it lasts whenever the bar is up. S does the
same. On a TV the button takes the focus as it comes, so OK skips. Credits that run to the end of the file have
nothing after them but the next episode, so there the button is **Next episode**, and the one it leaves counts
as watched.

Where they are is the server's to say, once it has a plugin that marks them (Jellyfin calls them *media
segments*; Intro Skipper is one that finds them). Without one, a file with chapters named for them ("Opening",
"ED", "End Credits", "Preview") is read by those names. A name can be wrong, so each kind has a length it does
not pass, and a film's "Ending" is left alone: that is as often its last act. A download keeps both.

In Settings, *Intros and recaps* and *Credits and previews* each show a button (the default), skip
automatically, or do neither. An automatic skip says what it skipped, with **Go back**, and is done once: going
back to an intro plays it. Credits at the end bring the card that counts down to the next episode instead.

**The scrubber is cut into chapters** when the file has marks, and fills to the pointer as
it crosses, so where you would land reads differently from where you are.

**Scrubbing shows a still.** Where the server has generated trickplay images, pointing at
the scrubber shows the frame for that position. Jellyfin packs them as sprite sheets — one
JPEG holding a grid of stills, one every ten seconds — so scrubbing a two-hour film costs a
handful of downloads rather than seven hundred; `TrickplayInfo` turns a position into a
sheet and a rectangle inside it, and the sheets go through the same bounded cache as the
posters. The chapter list shows the pictures the server extracted for the marks, when it
has them. Both are generated by scheduled tasks, so a fresh library has chapters and
scrubbing long before it has pictures of either, and both simply do not appear until then.

Settings → Playback → Quality caps the stream. **A bitrate on its own is
advisory**: with no device profile to evaluate, this server hands back the file and
the ceiling means nothing (measured against 10.10). So a capped request also sends a
profile that can direct-play nothing and transcodes to H.264/AAC over HLS — which is
what turns "keep it under this" into real re-encoding. Changing the ceiling re-opens
what is playing at the position it had reached.

Playback is reported back the way Jellyfin's own clients report it — started,
progress every ten seconds and on every pause, stopped — which is what drives
"now playing" in the dashboard, the Continue watching row, and the resume point
on every other device. Resume seeks client-side once the backend has loaded: the
stream URL always starts at the first byte.

## Requests (Jellyseerr / Seerr)

Connect a request server under **Settings → Requests** and the rail grows two buttons.
**Discover** is the server's shelves — trending, popular, coming soon — as the same posters
as the library's, each marked with where it stands: in the library, asked for, on its way.
**Requests** is who asked for what, with Approve and Decline for someone allowed to, and
Withdraw for your own while nobody has acted on it. Search asks both servers at once, so a
film the library does not have is one click from being asked for.

A title the library has opens the *library's* page, with its Play button — the request
server's `jellyfinMediaId` is the join. A series with some seasons in opens the discovery
page instead, which offers both the library and the seasons still to ask for.

A series in the library that is missing seasons says so on its own page, with a Request button
beside Play; something being downloaded shows how far it has got; and an allowance that is
nearly spent is said before the button is pressed.

Discover follows the request server administrator's own layout — every row of it, recently
added included — its order, its switched-off
rows, its custom rows (streaming-service rows among them) — and every row of titles that runs
past one page has a "See all" page — with genre rows (all of whose genres a "See all" shows at once) that open genre
pages, studio and network rows of
logos (each with a "See all" showing every one at once) that open everything a studio made or a network aired, and a name in a title's cast
opens everything that person is in. A bookmark keeps a title on the watchlist, which has a row on Home too (with its own
"See all" once it runs past a page). Someone the
server lets choose can send a request to a particular Radarr or Sonarr, quality and folder.
Something wrong with what is playing (no sound, the wrong subtitles) is reported from the
player's title strip, and whoever looks after the library reads the reports under **Issues**
— a rail button (with a count of open ones) for someone the server lets read everyone's: the
conversation, a reply box, Resolve and Reopen. Whoever reported it has **Your reports** instead:
their own, with a mark (and a toast) when one has been answered or resolved since they last
read it. And when something you asked for arrives, the app says so — the server
has no push channel, so it looks every few minutes, and says each arrival once.

**It speaks the one API Jellyseerr 2.x and Seerr 3.x share** (Seerr is what Jellyseerr and
Overseerr merged into in February 2026). There is no .NET client on NuGet, and the published
OpenAPI spec leaves out exactly the fields Aperture reads (`jellyfinMediaId`, per-season
status, request seasons) and gets status 6 wrong — so the client is hand-written over
`HttpClient` with a source-generated `System.Text.Json` context, the same shape as Junction's
GitLab client, and native-AOT safe for the same reason.

Signing in, three ways, in the order offered:

| | What is kept |
|---|---|
| **Your Jellyfin account, nothing typed** (Seerr 3.4+). The server opens a Jellyfin Quick Connect request; Aperture approves the code itself with the session it already holds. | the session cookie, in the OS credential store |
| **Your Jellyfin password**, for Jellyseerr 2.x or a Jellyfin with Quick Connect off. Sent once. | the session cookie |
| **The server's API key.** It is the administrator's, so Aperture finds your Jellyfin user among the server's users and acts as them (`X-API-User`); requests land in your name. | the key |

The session cookie lasts 30 days; after that Settings asks again. The request server is
paired with the Jellyfin server it fills — signing out of one closes the other, and
forgetting the Jellyfin account forgets its request server too.

Artwork comes from TMDB, or through the server's own image cache when its administrator
turned that on. **The poster cache only ever sends the Jellyfin session header to the
Jellyfin server** — it used to send it to any host, which was harmless while every poster
came from Jellyfin and would have handed the token to TMDB the moment discovery posters did.

To look at it without a server, `--seerr-demo` mounts a fixture request server beside the
fixture library; `--seerr <address> --seerr-api-key-file <path>` uses a real one:

```bash
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app aperture --seerr-demo --out shots 'click:@Discover' shot:discover
```

and `--probe` reads one from the command line, read-only, which is also the native build's
smoke test for this client:

```bash
dotnet run --project apps/Aperture/Aperture -- --probe jellyfin.home --api-key-file ~/jf.key --seerr seerr.home --seerr-api-key-file ~/seerr.key
```

## Installing it

Tagging `aperture-v<x.y.z>` builds a Windows installer and publishes it as a release
(`.github/workflows/aperture-installer.yml`). It packages the **Native AOT** publish —
one executable, no runtime to install — with the trimmed LGPL libmpv beside it, so
playback works out of the box rather than after a hunt for a decoder. Per-user by
default, so no UAC prompt for an unsigned installer.

Locally, the same thing:

```bash
dotnet publish apps/Aperture/Aperture -c Release -r win-x64
```

```bash
"%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" /DAppVersion=0.1.0 apps\Aperture\Installer\aperture.iss
```

(Copy `libmpv-2.dll` and a `LICENCE-mpv.txt` into the publish folder first — CI pulls
both from the `mpv-natives-ci` release.)

## Running it

```bash
dotnet run --project apps/Aperture/Aperture
```

**Diagnosing a server without a window**, which is also the smoke test for the native
build — everything it does goes through Kiota and System.Text.Json, the parts AOT could
break:

```bash
dotnet run --project apps/Aperture/Aperture -- --probe jellyfin.home --api-key-file ~/jf.key
```

```
jellyfin 12.1.0 at http://jellyfin.home:8096
signed in as viewer
2 libraries: Movies, Shows
read "Guardian Fitz": 9 chapters, 1 trickplay widths, artwork tag True
```

Without a libmpv the app still runs — browsing, artwork, everything but the
picture — and the Settings page says the decoder is missing. See
`src/HultUI.Media.Mpv/README.md` for where it looks.

To look at it without a window, the screenshot driver mounts the same tree:

```bash
# a fixture library, no server needed
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app aperture --out shots

# a real server, signed in with an API key from Dashboard → API Keys
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app aperture \
  --server http://jellyfin.home:8096 --api-key-file ~/jf.key --out shots settle:2000 shot:home
```

## On Android

`apps/Aperture/Aperture.Android` is the same app as an Android activity (plan 20, phase 5),
checked on the emulator so far. It needs the Android libmpv in `native/mpv/out/android-*`
(`native/mpv/build-libmpv-android.sh`, or the `mpv-natives` workflow's artifacts), which the
project packs when it is there. Build and install:

```bash
dotnet build apps/Aperture/Aperture.Android -c Debug -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true \
  -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk>
adb install -r apps/Aperture/Aperture.Android/bin/Debug/net11.0-android/org.hultui.aperture-Signed.apk
```

Below 600 DIP on the shorter side it uses a phone layout (`Halide.UsePhoneSizes`). The window
zooms with Android's font size, so a large one leaves fewer units: a 411-unit phone has 274 at 1.5
and 206 at 2.0. `Halide.FitTo` reads the width and sets two more steps, `Halide.Slim` (under 400)
and `Halide.Narrow` (under 320): a smaller rail and margins, and rows that put their buttons under
their words. `AtALargeFontSize_EveryPagesControls_AreWithinReach` walks every page at four sizes
and lists what is off the screen; add a new page to it.

A Debug build started with `-e demo 1` opens a made-up library instead of the sign-in, for looking at
the app with no server:

```bash
adb shell am start -n org.hultui.aperture/crc64a74877e600b1fa64.MainActivity -e demo 1
```

Its films play whatever file is at `files/demo/Videos/<id>/stream?static=true` in the app's
private folder (`run-as org.hultui.aperture`). `docs/ANDROID.md` covers what differs about
video there.

## Tests

```bash
dotnet test tests/Aperture.Tests
```

The live tests skip themselves unless `APERTURE_LIVE_SERVER` and
`APERTURE_API_KEY` (or `APERTURE_API_KEY_FILE`) are set — and the request-server ones
unless `APERTURE_SEERR_SERVER` and `APERTURE_SEERR_API_KEY` (or `_FILE`) are; those are
read-only, and never request anything. They exist because the
part of a client that breaks is never the part a fake can model. One of them
caught the thing this whole app turned on: **Jellyfin writes ids without dashes**,
which the SDK's JSON reader refuses. `Aperture.Core/JellyfinSerialization.cs` is
the fix, and it is why the client works at all.

## The look

**Halide** (`Theme/Halide.cs`) — near-black ground, warm off-white text, one
projector-amber accent. Two rules: the artwork is the brightest thing on screen,
and the accent is a mark rather than a surface. Sibling to Nocturne (Vesper), the
Junction register and Azimuth (Meridian).
