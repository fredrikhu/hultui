# Aperture — implementation plan

App #4: a Jellyfin client over the framework's video player. Written after slice
1 landed, so the first section is what exists rather than what was intended.

## Slice 1 — connect, browse, play (**done**)

| | |
|---|---|
| `Aperture.Core` | `JellyfinConnection` (address walk, probe, sign-in, API-key sign-in, resume), `JellyfinLibrary` over Jellyfin.Sdk, `IMediaLibrary` + the app's own records, `ApertureSettings` (file + credential store), `FakeMediaLibrary` |
| `Aperture` | Halide theme, shell (title bar + rail + navigation stack), connect form, Home, library grid, item page, search, settings, player sheet, `PosterCache` |
| tests | 35 unit + headless tests, 6 live-server tests (skipped without a server) |
| driver | `--app aperture`, with `--server` / `--api-key-file` for a real server |

Three things found on the way, each worth knowing before touching this code:

1. **Jellyfin sends ids without dashes.** `"Id":"1e2c7967a01c4918…"` is the `N`
   format; `System.Text.Json` reads only `D`. Kiota 1.x throws on the first user
   the client looks at, and 2.x silently yields `Guid.Empty`, which is worse. The
   fix is a converter on the serialization context the adapter is built with —
   `JellyfinSerialization.cs`. Without it the SDK cannot read this server at all.
2. **An API key is not a session.** It authenticates as the server, so playback
   reports are accepted (204) and not recorded: watch state belongs to a user
   session. Fine for browsing and screenshots, useless for proving the resume
   point — which is why that live test says so instead of failing.
3. **`/Items/Latest` hides what you have watched**, so a well-watched library's
   "recently added" row is empty. Aperture asks the ordinary item query sorted by
   date instead.

## Slice 2 — the Wholphin gap list, top tier (**done**)

Ranked against [Wholphin](https://github.com/damontecres/Wholphin)'s feature list, then
checked against what this server actually serves — which moved two of its headline
features down and one of ours up.

| | |
|---|---|
| Cast & crew | the detail page credits them, and a name opens everything that person is in |
| Favourites | a view and a rail key (0); the heart had nowhere to lead |
| Auto-play next | the server decides what follows; three in a row and it asks instead |
| Chapters | a list (C) and Page Up/Down; the films here carry 27 of them |
| Track memory | audio and subtitles remembered by language, "off" stays off |
| Keyboard | arrows walk every shelf, Enter opens, Space plays, and cards take real focus |

Framework changes that fell out: a rounded box clips its children round, and
`VideoPlayer.FocusPicture()` hands the picture the keyboard when it opens.

**What the server did not have yet** when this slice was written: trickplay images and
chapter images were not generated, `/MediaSegments` answers empty (no skip intro), and
there are no collections or playlists to browse. The first two were switched on later and
are now drawn — see slice 4.

## Slice 3 — the second tier (**done**)

| | |
|---|---|
| Play queue | play all, shuffle, and a queue you can see and jump around in |
| Filters | genre, unwatched and favourites, built from what the library actually holds |
| Card actions | mark watched, heart, play from the start — without leaving the shelf |
| Library as a list | the same virtual grid one across, with year, rating, runtime and genres |
| Home layout | rows move, hide and come back; the two “what now” rows fold into one |
| Quick Connect | sign in by approving a code, no password typed into this window |
| Streaming quality | a bitrate ceiling that really transcodes, applied to what is playing |

Framework changes that fell out: menus and other overlays are in the accessibility
tree, at the coordinates they are drawn, so assistive tech and the driver can reach
a menu entry at all.

One shape worth copying: Quick Connect waits on a **timer, one request per tick**,
not inside a single long call. A producer that blocks for minutes cannot draw the
code it is waiting for — and under the headless session, where producers run inline
at the top of a frame, it freezes the whole pump.

## Slice 4 — what the server generates (**done**)

| | |
|---|---|
| Scrubber stills | trickplay sheets, cut per position; the still's own time under it |
| Chapter pictures | the frame each mark starts on, beside its name in the list |

Framework changes that fell out: `IRenderContext.DrawImage(source, dest, sourceRect)` and
`ImageElement.SourceRect` (a sprite sheet is drawn, not cropped), `SliderElement.OnHoverValue`
(pointing at a track is not setting it), and `VideoPlayer.PreviewFrame`, which is how an app
answers for a position without the player knowing where stills come from.

## Slice 5 — the next obvious things

- **Season and episode pages beyond one level.** A season page lists episodes;
  a series with many seasons pages them.
- **Resume across devices mid-playback.** The heartbeat is there; what is missing
  is noticing that another client moved the position while this one was paused.
- **Search that searches as you type**, debounced, over `SearchTerm` — currently
  every keystroke past two letters starts a query.

## Slice 6 — what would make it a daily driver

- ~~**Native AOT publish.**~~ **Done 2026-09-24.** `PublishAot` is on, and there is an
  installer (`apps/Aperture/Installer/aperture.iss`, tagged `aperture-v*`). ILC does
  emit one trim warning — `Microsoft.Kiota.Serialization.Json` produced trim warnings
  (IL2104) — so the native binary was proven rather than assumed: `Aperture --probe
  <address> --api-key-file <path>` runs discovery, an API-key sign-in, the library
  list and a full item read (chapters, trickplay, image tags: the untyped payloads)
  and prints what came back. Against the real server, as a native binary, it does.
- **Multiple servers.** The settings file already holds a list and the credential
  store is keyed by server id; the UI assumes one.
- **Offline shelf.** Artwork is cached in memory only, so a server that goes away
  takes the posters with it. A disk cache under the config directory would make
  the app open instantly and survive a reboot.
- **Downloads.** `/Items/{id}/Download` is one call; the work is the library of
  what has been downloaded and playing from it when the server is unreachable.

## Slice 7 — requests, through Jellyseerr / Seerr (**slice 7a done**, 2026-09-30)

Researched first: Jellyseerr and Overseerr merged into **Seerr** (seerr-team/seerr, 3.x,
same `/api/v1` as Jellyseerr 2.x; Overseerr is archived and Plex-only). **No .NET client
exists on NuGet**, and the OpenAPI spec is missing the fields that matter here, so
`Aperture.Core/Requests` is hand-written: `SeerrHttp` (auth, errors), `SeerrServer`
(`IRequestServer`, mapping), `SeerrConnection` (address walk on 5055, probe, three sign-ins,
resume), `SeerrJson` (source-generated STJ), `FakeRequestServer`.

| 7a — done | |
|---|---|
| Connect | Settings card: Quick Connect bridge (no typing, Seerr 3.4+), Jellyfin password, or API key acting as your user; secret in the credential store, paired with the Jellyfin server |
| Discover | rail button; trending, popular and upcoming shelves with status badges; "Your requests" |
| Title page | TMDB hero, cast, "More like this", state line; Request (film), season picker (series), 4K where allowed; Approve/Decline for managers; the title's requests with Withdraw |
| Requests | rail button with a waiting count for managers; filters; everyone's / mine; approve, decline, withdraw on the row |
| Search | the request server answers beside the library: "Not in your library" |
| Jump | a title the library has opens the library's page (`jellyfinMediaId`) |

Traps found on the way, each now in a comment or a test:

1. **Status 6 is Blocklisted** (was "Blacklisted" before 3.0), 7 is Deleted. The spec says
   6 is Deleted — that is Overseerr's numbering.
2. **The request list has no "declined" filter**, and the validator answers any unknown query
   parameter or value with a 400 — including parameters a newer server added. Version-gate
   anything new (`RequestServerInfo.ParsedVersion`).
3. **`POST /request` can answer 202 with `{message}`** instead of a request (nothing left to
   ask for). Read as a failure with the server's sentence.
4. **`/auth/jellyfin` with a `hostname` is a 500** on a configured server — send only
   username and password.
5. **The poster cache sent the Jellyfin token to every host.** Now scoped to the Jellyfin
   origin (`PosterCache.Authorize`), with a test.
6. **Framework: `MaxWidth` on a stretched box clamped the box but not its children's
   layout** — a button at the far end of such a card was drawn outside it and could not be
   hit. Worked around in the picker at first; then it turned out the Settings page had it
   too, and **1.1.0 shipped with a Connect button that took no click**. Fixed in the layout
   engine (`ResolveAxis`: min and max bind before the content is laid out), which also
   fixed max-width text being measured unwrapped. Lesson: the headless tests clicked
   everything but the one button on the far side of a capped page.

**Verified against the lab server** (`http://jellyseer.home:5055` — one "r" — Seerr **3.3.0**
titled "Jellyseerr", key in `~/.secrets/seerr.key`), read-only: the six live tests pass,
the probe reads shelves, a series in full and the 27 requests with their titles, and the
views render real artwork. **All 22 `jellyfinMediaId`s on its requests resolve on
`jellyfin.home:8096`** (checked through the anonymous image endpoint), so the library jump
joins. 3.3.0 is below the Quick Connect bridge, so the Settings card asks for the Jellyfin
password there. **Not exercised live:** making, deciding and withdrawing a request — those
start real downloads, so they are covered by the wire tests only until someone asks for
something on purpose.

### 7b — done (two small things left, at the end)

**Done (2026-09-30):**

| | |
|---|---|
| Request from the library | a series' own Jellyfin page offers "Request Seasons 4–5" beside Play, and names seasons already asked for ("Season 3 on its way · 42%"); the join is the TMDB id Jellyfin scraped (`ItemFields.ProviderIds` → `MediaItem.TmdbId`) |
| Download progress | `mediaInfo.downloadStatus[]` — not in the spec, filled from Radarr/Sonarr's queue whenever the server loads a title, so request lists carry it too. A bar on the title page, re-read every 15 s while something downloads (and only then); "On its way · 68%" in the list |
| Quota | under the Request button ("3 of 5 film requests left this week"), which is disabled when spent; the season picker ticks no more seasons than the allowance and won't send more |
| Hide switches | `hideAvailable` and `hideBlocklisted` applied as the server's web client applies them (the latter only for blocklist managers); `hideRequested` is not applied by that client, so not here either |

Two things worth knowing: the server's `limit: 0` means *unlimited*, and a download's
`timeLeft` is the downloader's own .NET `TimeSpan` string (`1.02:03:04` past a day). The
library-page button is covered headless only — there is no Jellyfin key on the dev box to
drive it against the real pair.

**Done, second half (2026-09-30):**

| | |
|---|---|
| The administrator's layout | Discover follows `/settings/discover` (open to any signed-in user): its order, what is switched off, and custom rows by the name they were given (genre, keyword, search, studio, network) |
| Genres | "Films by genre" / "Series by genre" rows of backdrop cards (`/discover/genreslider/*`), each opening a genre page that pages with "Show more" |
| People | a name in a title's cast opens their page: picture, biography, and every film and series they are credited with, once each, newest first |
| Watchlist | a bookmark on the title page and a "Your watchlist" row; the list carries only ids, so titles and artwork come from the detail cache |
| Advanced requests | for `REQUEST_ADVANCED` (or managers): a "Request with options…" button beside Request, and the same chips in the season picker — server (when there is more than one), quality profile, root folder with the room left in it |
| Report a problem | from the player's title strip: picture / sound / subtitles / something else, this episode or the whole series, a description; filed against the request server's own record of the title |
| Arrival toast | "Sandline: Part Two is in your library", with Open — polled every five minutes (the server has no push); the first look announces nothing, and what was announced is kept in the settings file |
| CSRF protection | the `_csrf` secret and `XSRF-TOKEN` are kept from any response and sent back on writes; a first write refused for CSRF fetches them and is sent again once |

Traps on the way:

1. **A new call swallowed a 401.** The layout read fell back to the default layout on any
   failure — including a session the server had ended, which the rest of the app treats
   as "close the request server". Caught by the existing session-ended test.
2. **Escape bubbles.** A handled Escape in the report panel still reached the player
   sheet's own handler, which stops the film. The panel stops propagation, and the sheet
   now ignores a handled Escape. Keys typed into the report go to the text box, not the
   player's shortcuts (a space in "out of sync" used to be Space: pause).
3. **Removing from the watchlist takes `mediaType` from 3.2** and a 3.1 server refuses the
   parameter outright, so it is sent by version. Adding answers 409 for "already on it",
   which is success.
4. **Left out, deliberately:** `hideRequested` (the server's web client does not apply it
   either). Recently added, studios, networks and streaming-service rows were on this list
   too, until they were added (below).

Verified against the lab server, read-only: the layout (all twelve built-in rows), the
genre rows and a genre page, a person, the watchlist, and Radarr's profiles and folders
(`radarr.home`). Making a request, reporting a problem and the watchlist writes are covered
by the wire and headless tests only.

**Since:** the watchlist has a row on Home, after the "what now" rows — what the library
already has first, since that is what can be played — and moves, hides and comes back
like any other row. Home's rows can now hold discovery titles (`HomeRow.Titles`).

**Since, issues:** an **Issues** rail button for someone with Manage issues or View issues
(the badge — open reports — only for Manage issues). The list starts at the open ones
(Open / Resolved / All), each row saying what kind of problem, which episode, who and when,
and the first line of the report, with a Resolve tick for a manager. A report's page has the
conversation oldest first, a reply box, and Resolve or Reopen — "Reply and resolve" when
something is typed, the reply sent first so a refused resolve still leaves it said. A reader
without Manage issues sees the conversation and no box; the server lets the reporter answer
their own report too, so the box follows that rule rather than the permission alone.

Wire details: the list (`GET /issue`) joins the reporter and comments but not the comments'
authors — only `GET /issue/{id}` does — so a reply or a status change is followed by a
re-read of the issue. `problemSeason: 0` means "not about one episode". And the server says
"not yours to change" on `POST /issue/{id}/{status}` with a **401**, which everywhere else
means the session is gone; the client turns it into a refusal so it never signs anyone out.
Verified read-only against the lab server (list, filters, counts — it has no reports yet, so
the mapping of a real one rests on the wire tests, written from the server's source).

**Since, a reporter's side:** someone with Create issues but neither Manage nor View gets
**Your reports** on the rail instead of Issues — the server already limits `/issue` to their
own. The list shows everything by default (a resolve is news to a reporter, not something
done with) and leaves their name off every row. News is a report with more messages than
when its reporter last read it here, or resolved or reopened since: a dot on the row, the
badge, and — on the arrival watch's five-minute look — a toast, "Your report on Stonereach has
an answer", said once per change. The server keeps no read state, so it is in the settings
file (`SeenIssues`, per request server); a report never read here counts as read at one
message and open, which is how it was filed, and the first look records everything without
calling it new. `/issue/count` is everyone's whoever asks, so the badge comes from the
user's own list, never from it.

One gap: the list does not say who wrote each message, so a reply the reporter made on the
website reads as news here until they open it. Replies made in Aperture never do — the
re-read report is marked read before the lists look again.

**Since, studios and networks:** the layout's Studios and Networks rows are drawn. The API
does not serve either list — the server's web page compiles them in (Seerr's
`StudioSlider` and `NetworkSlider`: 11 studios, 22 networks, TMDB ids and logo paths) — so
Aperture compiles the same lists in (`DiscoverCompanies`), in the same order, and the rows
cost no call. Logos are asked for with TMDB's own duotone filter
(`w300_filter(duotone,ffffff,bababa)`), which turns them white as the web page does; the
server's image cache passes the path through unchanged. A card opens the studio's films
(`/discover/movies/studio/{id}`) or the network's series (`/discover/tv/network/{id}`), a
page at a time, on the loader genre pages use. A live test fetches every compiled logo and
the first studio's and network's titles, so a list gone stale shows up there.

**Since, streaming services:** a streaming-service row is a custom row the administrator
makes (types 20 and 21 — there is no built-in one), drawn by the name it was given. Its
data is what the server's web page writes from its provider picker, `SE,8|337` — a region,
then TMDB watch-provider ids, any of which will do — and its own page splits it at the comma
into `watchRegion` and `watchProviders` on `/discover/movies` or `/discover/tv`. Data that
does not read that way leaves the row empty rather than sending the query without the
filter, which answers with every film there is under a heading that says "Netflix". The lab
server has no such row, and making one would change its layout, so the live test makes the
row up in memory: Netflix in the US reads fewer titles than no filter, and Netflix or
Disney+ more than Netflix alone.

**Since, "See all":** a row of titles whose first page is not all of it gets "See all" at
the end of its heading, opening the row as a wall that pages with "Show more"
(`ApertureView.DiscoverAll`, on the loader genre and studio pages use) — custom rows first,
then the built-in ones too: trending, popular and upcoming through the slider routes, the
watchlist through its own (and, as on its row, not thinned by the server's hide switches:
it is a record, not a shelf). Recent requests' "See all" is the Requests list itself, reset
to everything (and everyone's, for someone who decides them). Home's watchlist row has one
too, before its menu; both watchlist rows open a fixed route (`DiscoverAll` with id
`watchlist`) rather than a layout row's id, since the list is the user's and opens whether
or not the administrator's layout has a row for it. The wall is in the server's order; only
the row's first page puts what the library has first. A genre row holds every
genre already, a page at a time; its "See all" (once they do not fit on one page) is all of
them at once as a wrap of the same cards (`ApertureView.DiscoverGenres`, id `movie` or `tv`,
its own load so it stands without the rows). Studio and network rows got the same after:
every studio or network at once (`ApertureView.DiscoverCompanies`, id `movie` or `tv`) —
the lists are compiled in, so the page has nothing to load. The route carries only the row's id; the row itself is found in the
layout as last loaded, and one no longer there says so rather than guessing. It is a real
button, not a link-styled box: only `ButtonElement` answers Enter and Space.

Its label's colour turned up a framework bug: a button's text colour and size never reached
its label on the first style pass — `StyleResolver` resolved an element's inherited style
before asking the element's `ApplyTheme` for it — so a label drew in its parent's colour
until something re-dirtied the button (the issue page's "Reply" drew light on gold while
disabled, and went dark only once typing enabled it). Fixed in the resolver; see `docs/THEMES.md`.

**Since, recently added:** the layout's "Recently added" row is drawn after all — Home's
Latest rows are per library and from Jellyfin, this is the request server's own record of
what arrived, across libraries, newest first (`GET /media?filter=allavailable&sort=
mediaAdded`, twenty a page). The records carry ids only, so each title comes from the
detail cache, with the record's own availability and Jellyfin id (the fresher); one whose
title will not load is left out. Shown for whom the server's page shows it — managers and
"view recently added" — and never thinned by the hide-available switch, which would empty
it. It has "See all" like any row of titles. Live, read-only: the lab server's 28 arrivals
read with titles, and the first page's cards open in the library.

**Still open:** nothing on the Discover page; every row of the server's layout is drawn.

## Slice 8 — new seasons of series watched through (**8a done**, 2026-11-22)

Designed first and confirmed: a Home row from Jellyfin alone; the request server's "Season 4 is
out, not in your library" is a later add-on to the same row.

| 8a — done | |
|---|---|
| The watch | `Aperture.Core/SeasonWatch.cs`: a pure detector (`NewSeasons`, `StillNew`) and one look (`LookAsync`) over two lean calls on `IMediaLibrary` — series by "date episode added" (`DateLastContentAdded`, field `DateLastMediaAdded`, provider ids) and seasons with `RecursiveItemCount`, `DateCreated` and user data |
| Cost | one probe call per look, plus one per changed or carded series; the first look and a re-scan (all 25 probed series changed) read every series and season a thousand to a page; a server that sends no dates is read in full each time |
| The row | "New seasons" after the "what now" rows; the card is the new season's first episode with a "New season" mark; Dismiss, Stop watching (card menu), Clear all (row menu); Dismiss keeps the cursor in its place |
| Muting | for good: matched on the Jellyfin id or the TMDB or TVDB id, so a re-added library does not unmute; Settings lists them with Watch again |
| State | notices, dismissed (200 newest) and muted in `ApertureSettingsData.SeasonWatch`, per server **and user**; the baseline in `season-watch-<server>-<user>.json` beside the settings |
| When | 30 s after the library opens, every 30 min, F5, and after a film (the data generation); marking a card's episode watched looks at once |

Decisions worth knowing before touching it:

1. **Season numbers, not dates, decide "new".** A re-scan or a re-added library rewrites dates;
   numbers do not move. A series the last look never saw is the baseline, not news — which is
   also why a re-added library (all new ids) brings no burst of cards.
2. **The series counters are not used.** Jellyfin's series `UnplayedItemCount` includes the
   specials and cannot say which season is unwatched; the watch reads seasons.
3. **Dismissed and carded seasons may stay unwatched.** Without that, a dismissed Season 3 left
   untouched would block Season 4 from ever counting as news.
4. **The look applies over what the user did meanwhile.** It runs off the UI thread with a copy
   of the notices; a Dismiss or a mute made while it looked wins.
5. **A gap filled in is not news.** Found on the lab server: a series with season 5 watched in
   January and seasons 1–3 downloaded a week ago read as "Seasons 1–3 are new". A new season has to
   be numbered above every season already watched; one below it is a backfill, and while it stays
   unwatched the series is not caught up either.

**Verified live, read-only** (`LiveServerTests.TheSeasonWatchReadsWhatItNeedsAndASecondLookIsOneCall`,
which prints what it saw; it needs `APERTURE_LIVE_SERVER`, a key and `APERTURE_USER`): all 19
series carry `DateLastMediaAdded` and a TMDB or TVDB id and come back newest first; seasons carry
`RecursiveItemCount` (equal to the children count), an unwatched count within it, and a date added.
The first look is 3 calls in 65–120 ms; a second with nothing changed is 1 call. Not exercised: a
series without season folders (the lab server has none), and a sweep of hundreds of series.

### 8b — done (2026-11-22)

| | |
|---|---|
| Toast | once per new season, when a look adds it to the row or a season to it: "Glass Harbour: Season 3 is in your library" with Play (from the row's card, or fetched); several are one toast whose Show opens Home with the cursor on the row |
| Quiet | held while a film plays and said when the player closes (if still on the row); never while the row is hidden; one toast per arrival — the arrival watch and this one share the set of series named this session |
| Series page | "Season 3 is new · added 2 days ago" above the seasons, beside "on its way"; the season's card marked New |
| Next up | leaves out an episode the New seasons row shows (and so does the combined Up next), unless that row is hidden |

### 8c — done (2026-11-22)

| | |
|---|---|
| The rule | `SeasonWatch.OutSeasons`: for a caught-up series, the request server's seasons that have aired (`DiscoverSeason.AirDate`, now read), have episodes, are not asked for, and are numbered above every season the server marks available — so the comparison stays inside TMDB's numbering, which is not always the library's, and a gap below is not offered |
| The look | `SeasonWatch.OutLookAsync`: every series and season read once (two calls), then one `GetDetailAsync` per series that is caught up, still running (Jellyfin's `Status`, now `MediaItem.SeriesStatus`; "Ended" is skipped), has a TMDB id and is neither muted nor on the row; a second apart. A series the server cannot look up is skipped; a server that is off stops the look |
| When | 90 s after the request server opens, every 12 h, F5; only for someone who may ask for series; kept in memory, no toast |
| The card | the library's series (fetched for its artwork) after the library's own cards, with a quiet "Not in library" mark; Enter opens the series page; the menu has Request Season N…, Dismiss (kept apart from the library-season dismissals, so the same season arriving later is still news) and Stop watching |
| Request | opens the season picker with just the out seasons ticked (as many as the allowance covers); a request made for the series takes the card off the row |

Found on the lab servers, read only (`LiveRequestServerTests.TheOutSeasonLookAsksOnlyAboutSeriesWatchedThrough`):

1. **A season with no number is extras, not a numbering.** An anime series there has "NC" and
   "OVA" seasons with no index; the rule had made any unnumbered season disqualify the series. Now an
   unnumbered season counts neither way, as the specials do, which still leaves a series numbered
   straight through unqualified (it has no numbered season at all).
2. **The request server answers 500 "Unable to retrieve series."** for a TMDB id it cannot find
   as a series, and that one failure ended the whole look. Now such a series is skipped and
   counted; only an unreachable, slow or signed-out server stops the look.
3. 19 series (7 continuing, 12 ended): 2 library calls, 4 request-server calls (1 skipped), about
   a second at 200 ms apart; one finding — a series whose library has season 2 (watched), whose
   request-server record has seasons 3 and 4 aired and unasked for, and whose season 1 (also
   missing) is below what is watched, so it is not offered.

## Slice 9 — metadata, shown and refreshed (**done**, 2026-12-28)

| | |
|---|---|
| Show metadata | a page per item (`ApertureApp.Metadata.cs`) from the one full item read, `GetMetadataAsync`; the wording of codecs, layouts and ids is `MetadataText`, checked against a tally of what the lab server's files hold |
| Refresh metadata | `POST /Items/{id}/Refresh` with the query Jellyfin's web client sends for each choice (`ApertureApp.MetadataRefresh.cs`); offered when `/Users/Me` says administrator |
| Knowing when it is done | the item's `Etag`, asked for alone, every 3 s for at most 40 looks |

1. **A full refresh always saves the item; a scan saves it only when something changed.** That is why a
   scan nobody sees end says nothing, and the other two say that the server is still busy.
2. **A series is saved before its episodes.** The page is read again when the series is, and an episode's
   new text can come after that; F5 fetches it.
3. **Selectable text is a Tab stop.** Twenty values stood between two buttons, and on a TV they kept Down
   from reaching the page. They have `TabIndex` -1, and the page itself is what scrolls.

Only reading was tried on the lab server: the refresh itself is tested against a server in the test process.

## Slice 10 — skip intro and credits (**done**, 2026-12-28)

| | |
|---|---|
| Where they are | `GET /MediaSegments/{id}`, else the chapters' names (`Aperture.Core/MediaSegments.cs`) |
| The button, S, the two settings | `ApertureApp.Skip.cs` |
| Offline | the server's marks are kept with a download, as its chapters were |

1. **The lab server has no segments at all**, as it has no plugin that makes them, and that is the usual state of
   a Jellyfin server. 78 of 150 episodes sampled there have named chapters, so the names are what makes this
   work today.
2. **A name is a hint, so each has a limit.** Over 1,178 episodes "Opening" was 86 to 109 s long and "Intro" 21 to
   1,347 s: a few files call the whole episode that. The limits are in `MediaSegments.KindOf`.
3. **The credits can start at 79 % of an episode**, and Jellyfin marks as watched only what stopped past 90 %.
   Going on from the credits reports the full length as where it stopped.
4. **A seek is not where the film is yet.** The backend can report the old position after it, which put the
   playhead back in the intro and brought the button up again; those reports are not looked at.

## Things deliberately not done

- **A device profile, by default.** Aperture tells the server it can direct-play and
  lets it decide, because mpv plays what the server would otherwise spend CPU
  converting. The one exception is a quality ceiling: a `MaxStreamingBitrate` with no
  profile behind it is ignored, so a capped request sends a profile that can
  direct-play nothing (see the README).
- **SyncPlay, live TV, music.** Each is its own app inside the API; the music
  libraries are filtered out of the home screen rather than half-rendered.
- **Editing metadata.** Aperture can ask the server to refresh what it knows (slice 9).
  Changing what a film *is* by hand belongs in the server's own dashboard.
