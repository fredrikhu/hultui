# Video Playback

How to put a video in a HultUI app. The design and the reasons behind it are in
[design/MEDIA.md](design/MEDIA.md); this page is the consumer's view.

```csharp
using HultUI.Media;          // MediaPlayer, MediaSource, Video, VideoPlayer, VideoPlayerTheme
using HultUI.Media.Mpv;      // MpvBackend
using HultUI.Media.Testing;  // FakeMediaBackend, TestClip (ships inside HultUI.Media)
```

## Packages

| Package | What it is |
|---|---|
| `HultUI.Media` | The backend contract, the reactive `MediaPlayer`, `VideoElement`, the `VideoPlayer` overlay component, and `FakeMediaBackend` for tests. **No decoder.** |
| `HultUI.Media.Mpv` | The libmpv backend: bindings and `MpvBackend`. **No native library**; it loads whatever libmpv it finds (below). |
| `HultUI.Media.Mpv.Natives` | A trimmed LGPL libmpv for `win-x64` and `linux-x64` under `runtimes/<rid>/native/`. Built by the `mpv natives` workflow, not part of the solution. No macOS build yet. |

An app that never plays video references none of these and pays nothing.

## The shape

```csharp
var player = new MediaPlayer(new MpvBackend());       // one per video, on the UI thread
player.Open(MediaSource.FromFile(path), autoPlay: true);

// in Build():
var view = Video.New(player).FlexGrow(1);              // a VideoElement: an ImageElement fed by the player
// or the whole overlay — transport bar, keys, auto-hide:
var ui = new VideoPlayer(player) { JumpStep = TimeSpan.FromSeconds(10) };
ui.FullscreenRequested += () => {                      // full screen is the app's to grant
    window.ToggleFullscreen();                        // borderless, no mode change
    ui.IsFullscreen = window.IsFullscreen;            // the overlay draws off its own flag
};
```

`MediaPlayer` is signal-backed: `State`, `Position`, `Duration`, `VideoSize`,
`Buffering`, `Error`, the track lists and `IsPlaying` / `HasMedia` / `HasVideo` are all
tracked when read inside a `Build()`. **State is the backend's word**: `Play()` does not
set `State` to `Playing`; the backend does when it is. The exceptions are the settings a
backend does not echo — `Rate`, `Volume`, `Muted` — and `Position` on a `Seek`, which
moves at once so a scrubber lands where it was dropped. Every setter and command must be
called on the UI thread.

**`Position` changes ten times a second while playing**, so a `Build()` that reads it
rebuilds that often. Read it untracked there (`ReactiveScope.Untracked(() =>
player.Position)`) and keep what shows it current from an `Effect`, as `VideoPlayer` does
for its elapsed time and scrubber; see
[A value that changes ten times a second](REACTIVITY.md#a-value-that-changes-ten-times-a-second).
A position report used to rebuild the whole player (41 KB); it now rewrites two elements.

**Scrubber previews.** `VideoPlayer.PreviewFrame` is a `Func<TimeSpan, VideoPreviewFrame?>`
the app supplies; the player asks it for the position under the pointer while the scrubber
is hovered or dragged and floats the still above the bar, with the frame's own time under
it. A `VideoPreviewFrame` carries an `IImageSource`, an optional `Source` rectangle and an
optional `Time`. The rectangle is what makes a server's thumbnails usable: they arrive as
sprite sheets — a grid of small frames in one JPEG — and `ImageElement.SourceRect` draws one
cell of it without cropping a bitmap per hovered second. The `Time` is the still's own
position, rounded to whatever interval the sheet was made at, because a still every ten
seconds cannot honestly be labelled 4:57. Answer from a cache and start the fetch on a
miss: the provider is called once per frame drawn while the pointer moves along the track,
and during a build, so it must not block, and returning null simply means no preview this
frame. The card on screen is moved, and given its new still and time, in place; only a card
that comes or goes builds the player. A hover built the player on every frame the pointer
moved (about 42 KB a frame, headless) until plan 17's round 4; it now costs about 2 KB a
frame, most of it the pointer events themselves.

Keep only the sheets the preview asked for last, and let go of them when the bar hides
(`ControlsVisible` goes false: no card shows without the bar), when playback stops and when
the item changes. A sheet is large decoded (a 149-minute film on Jellyfin's defaults is nine
sheets of 3,200 × 1,440, 17.6 MB each), so a cache bounded by count is no bound on memory:
until plan 17's round 21 Aperture kept every sheet a scrub touched, 158 MB, for the rest of
the session, and until round 22 the last two for the rest of the film, 37 to 50 MB of video
memory in a Vulkan window. Keep at least two: while the newest sheet downloads, the card
still draws the one before. `ControlsVisible` reads signals, so an `Effect` that reads it
runs as the bar shows and hides. Aperture's `KeepSheet`, `DropSheets` and
`DropSheetsWithTheBar` (ApertureApp.Preview.cs) do this.

**A still that arrives later.** A provider that answers from a cache has no answer at first
for a point it has not made or fetched yet. When that still arrives, call
`VideoPlayer.RefreshPreview()` on the UI thread (post it from the worker): the player asks
again for the point being hovered and shows the answer without the pointer having to move,
in the card already on screen where it can. It does nothing while nothing is hovered, so call
it for every still. Do not rebuild your app for it: the card belongs to the player, which an
app's build does not rebuild. Reel did that for each of a file's 120 stills (2 KB a still, 6 KB
with a screen reader, headless), and a pointer resting on the scrubber still saw a new still
only when it next moved; Aperture's sprite sheets had the same gap.

**Stills for a file on disk.** Nothing has made a sheet for a local file, so `ScrubPreviewCache`
makes up to 120 stills in the background and answers `PreviewFrame` from them; Reel's
(ReelApp.Preview.cs) is the example. With `MpvFrameSource` a second, silent mpv seeks the file
and hands each frame over as pixels, shrunk by mpv to `StillWidth` pixels wide. Set that to the
card's width times the window's display scale (`PreviewWidth` × `Window.DisplayScale`), so a
still is drawn pixel for pixel: 176 on a display at 100 %, where a 16:9 still is about 70 KB and
a full set of 120 is 8 MB. Unset it is 352, twice the card's 176 points, sharp up to 200 %: about
280 KB a still and 33 MB a set. A 4K frame at its own size is 33 MB alone. A move to a display at
another scale arrives as `Window.Resized`; set the width again there, as Reel does. The stills
made from then on use the new width; when it is wider, the ones made so far are made again, each
shown until its replacement lands, and when it is narrower they stay. The decode the cache takes
is then never called; it is for a source of your own that returns encoded images, and it should
scale them to `StillWidth`. Until plan 17's round 22 mpv wrote each still to a PNG, which the
trimmed libmpv builds cannot do (they have no image encoders), so Reel never showed one.

**Chapters on the scrubber.** `VideoPlayer.ChapterMarks` is the list of positions where
chapters start; the player cuts the scrubber into one piece per chapter and leaves it alone
when the list is empty. It knows nothing else about chapters — the app hands over the marks
it has, and converts them once per change rather than once per frame.

**Naming a track.** A backend makes its tracks with `MediaTrack.FromMedia(id, title, language)`:
the language name leads and the file's own
title follows — "English · Stereo", "Japanese · Stereo". Either half alone is enough,
and a file that says nothing leaves "Track 3". Do not name a track by its embedded title
alone: a dubbed release is routinely muxed with the same title on every audio track, so
the menu ends up offering the same word twice and the one field that tells them apart is
the one that got dropped. `MediaTrack.LanguageName` maps the ISO 639 code, including the
639-2/B forms Matroska tends to carry (`ger`, `fre`) which the runtime does not know.
`Title` is English in every language, so an app can remember a track by it; show
`DisplayTitle`, which has the language's name in the app's [language](LOCALIZATION.md).

`MediaSource.FromFile(path)`, `FromUri(Uri)`, `FromUri(string)`, `FromStream(stream,
displayName)`. The string form keeps its `Url` verbatim even when .NET cannot parse it
(mpv's `av://lavfi:testsrc` is one), so a backend gets what you typed. The mpv backend
plays files and URLs, not streams.

**Subtitle files beside the video.** `source.WithSubtitles([new ExternalSubtitle(location,
title, language)])` opens the video with subtitle files it does not carry: a `.srt` or `.ass`
on disk or at a URL. They become subtitle tracks, named as embedded ones are
(`English · Forced`); the title is the menu's word beside the language, else the file's name
(a URL's last segment, never its query, which can carry a key). The mpv backend adds them with
`sub-add` on its event thread at `MPV_EVENT_FILE_LOADED`, before it reports the tracks, so a
language preference applied at the first tracks report can pick one. An https location goes
through the same .NET client as the video. A file that will not load is left out with a line
on stderr; the video plays. `FakeMediaBackend` lists them after its own `SubtitleTracks`.

## When the graphics driver restarts

The video goes on where it was, a paused or an ended one with the frame it stood at, and the sound plays on
([THREADING.md](THREADING.md#when-the-graphics-driver-restarts)). A backend of your own that draws with OpenGL
(`IGpuFrameRenderer`) gets `ReleaseGL` and then `PrepareGL` again, in another context.

## Traps

**`Play()` straight after `Open()` is a no-op with mpv.** A backend loads
asynchronously, and the mpv backend ignores `Play`, `Pause`, `Stop` and `Seek` until
the file is loaded. Pass `Open(source, autoPlay: true)` instead: the player waits for
the load and then plays. `FakeMediaBackend` loads synchronously, so a test that calls
`Play()` after `Open()` passes and the app built the same way does not.

**A player pauses when the app leaves the screen.** On Android, Home, the app switcher and
the screen lock raise `Application.EnteringBackground`. Every `MediaPlayer` made while that
application was current pauses then, and a pending `autoPlay` is dropped. Nothing resumes it on
the return; the user does. Playing on in the background (audio with the screen locked) is a
later opt-in (`docs/design/APP-LIFECYCLE.md` §7). On Windows and Linux this never happens.

**The video does not load until it has been drawn once.** With `vo=libmpv` a file
cannot start without a render context, and the kind of context is only known at the
first draw. `VideoElement` renders even before the first frame for exactly this reason;
a player whose element is never mounted stays in `Opening`.

**Your `Build()` is not a playback clock.** A playing film rebuilds the `VideoPlayer`, which
is a component of its own, not the app around it: during quiet playback the app's `Build()`
hardly runs. Work that a film drives belongs in an `Effect` made with the player and disposed
with it: a progress report or a resume save in one that reads `Position` and checks
`Application.Time`, a resume seek (once `Duration` is known), track memory and the end of a
file in one that reads `State`, `Duration` and the track lists. Aperture's ten-second report
and Reel's fifteen-second save waited in `Build()` and never ran while a film simply played;
see [`Build()` is not a clock](REACTIVITY.md#build-is-not-a-clock).

**A plain property on a component does not rebuild.** `VideoPlayer.JumpStep` is
signal-backed because the transport buttons carry it in their accessible names
("Back 10 s"); anything your own `Build()` reads must be a signal too. See
[REACTIVITY.md](REACTIVITY.md#lifecycle-hooks).

**A thread the frame waits for must never post.** The mpv GL path renders inside the
frame and waits on mpv's own thread; if that thread called `InvokeOnMainThread` (which
wakes the loop through `SDL_PushEvent`) during a live resize, the two would wait on each
other forever. The backend hops its repaint request through the thread pool for this
reason. A backend of your own must do the same; a plain producer that only publishes
frames and posts is fine, because nothing in a frame waits for it. See
[THREADING.md](THREADING.md). Its `IVideoSink.RequestRepaint` is also answered while the
window is moved or resized on Windows, inside the modal loop where posts wait: the video
keeps its own frame rate there. A GPU source of your own that signals only by posting is drawn
there at SDL's live-resize timer rate (about 64 frames a second), not at its own, and no longer
freezes: posted work goes undrawn only while some source asked for a frame in the last 100 ms.
With no such source on screen, other posted work draws once rather than on every timer tick.

**The converse: the UI thread must never wait for a decoder that is waiting for it.** In GPU
mode the UI thread is the render thread, and mpv's core waits up to 200 ms after every load and
seek for it to draw the first frame. So `MpvBackend` queues every command
(`mpv_command_async`, `mpv_set_property_async`) and takes a frame that arrives before the
video's size is known without drawing it (`IGpuFrameRenderer.SkipFrame`). A synchronous seek
used to freeze the window for 200 ms on nearly every step of a scrub. A backend of your own
with the same kind of wait needs both.

**A minimized window is not drawn, and its video still plays.** The window serves each GPU
source it shows through `IGpuImageSource.ServiceUndrawn`, and `GpuFrameSink` takes the waiting
frame without drawing it (`SkipFrame` again) and sets up a new player's render context. Without
that, mpv waited 200 ms for each frame and dropped it, and a file opened while minimized never
loaded. A backend of your own that waits for its frames to be taken should say so through
`FrameMayBeWaiting`.

**A `VideoElement` listens only while a window shows it.** It subscribes to
`FrameArrived` at its first paint (or on mounting into a shown tree), never from a
rebuild's throwaway twin, and unsubscribes on unmount or on the first frame that finds
it no longer hosted. `Window.SetRoot` and an overlay's close unmount nothing, so after
either the window tells the video it left (`IWindowClaimant`). The video stops listening
then, and takes back the frame rate and the display it asked for (docs/design/TV-VIDEO.md
§5, §7). Removing a panel unmounts the video inside it like any other descendant. Before this,
`VideoPlayer` collected one dead listener per rebuild:
47 after four seconds of 10 fps playback in `VideoElementTests`.

**On the Vulkan renderer a video is handed a target the renderer owns, and it is not
8-bit sRGB.** An app that plays HDR video asks for that renderer with
`new Application(..., renderer: RendererKind.Vulkan)`, as Reel and Aperture do, and
`HULTUI_RENDERER` overrides the choice either way. It composites Vulkan images, so it cannot
draw a GL texture a source made for itself: it lends one instead, through
`IExternalGLSurface.TryAcquireFrameTarget`, backed by an `RGBA16F` image shared with a
hidden GL context, one per source, so a video and a web page can play in one window. On an HDR display that target also asks for **linear light with its
range intact**, and the frame comes back saying what its 1.0 means in nits
(`GpuFrame.ReferenceWhiteNits`). It also asks for **wide gamut** (`GpuFrameTarget.WideGamut`):
colours outside BT.709 kept as negative values, which the scRGB swapchain shows as the colours
they are. mpv takes these as target options, set asynchronously, and the backend labels a
frame with the settings mpv has confirmed rather than the ones it was asked for.

**That target is linear only while the window's swapchain is half-float, and the swapchain
is half-float only while an HDR video is on screen on an HDR display** (2026-11-12; before,
whenever the display was HDR, which kept an NVIDIA driver thread waking ~96 times a second at
rest). So the first frame of an HDR video is drawn tone-mapped on the 8-bit swapchain; the window
then rebuilds its swapchain once, and the video is HDR from its third frame, about 210 ms after
its first picture. A paused video keeps the half-float swapchain; it goes back to 8-bit once the
video leaves the screen or the next file says it is SDR. What counts as an HDR video is
`MpvBackend`'s reading of the video's own transfer (PQ or HLG), never what it was asked to
write; any other producer's picture counts as SDR. `HULTUI_VULKAN_F16=1` keeps the half-float
swapchain all the time.

A producer that ignores all this keeps working — it writes encoded pixels, reports a
reference white of zero, and is composited as before. But a producer that renders into
the lent target must read `GpuFrameTarget`: **its `InternalFormat` is not `GL_RGBA8`, and
telling the decoder otherwise, or telling it nothing, throws the extra bits away.** mpv
assumes 8 bits and dithers to them unless it is passed
`MPV_RENDER_PARAM_DEPTH` — measured, not guessed.

None of that reaches the GL renderer, which still lends nothing and receives an ordinary
encoded texture. The whole design, and the traps that go with it, is in
[design/HDR.md](design/HDR.md) — **read its Traps section before touching the Vulkan
video path.**

## `VideoPlayer`

The overlay: a transport bar (play, back/forward by `JumpStep`, scrubber, volume, rate
menu, full-screen button) that appears on pointer movement, a key, or the focus coming to one of its
controls, and fades out.

| Member | Default | Meaning |
|---|---|---|
| `AutoHideControls`, `AutoHideDelay` | `true`, 2.5 s | the bar hides while playing and the pointer is still, unless the keyboard has one of its controls |
| `FadeDuration` | 300 ms | fade-out; fade-in is half of it |
| `SeekStep` | 5 s | Left / Right |
| `JumpStep` | 10 s | J / L and the two buttons; signal-backed |
| `FocusPicture()` | | hands the keyboard to the picture so the transport keys work without clicking it first. Takes effect on a later build when called before the player is mounted — a component's first build runs in its constructor, where there is no focus manager to ask |
| `FullscreenRequested`, `IsFullscreen` | | the component knows no window: it raises the event and you set the flag once you have done whatever full screen means for the app. `Window.SetFullscreen` / `ToggleFullscreen` is the borderless kind — the window covers its display with no chrome and the display mode is left alone. An app that draws its own title bar must stop drawing it while `Window.IsFullscreen`; maximizing instead leaves the task bar over the picture |
| `ControlsVisible` | | true whenever paused, unless Back on a D-pad put them away |
| `PreviewFrame`, `PreviewWidth` | null, 176 | the still over the scrubber, asked for the hovered position (see Scrubber previews above) |
| `RefreshPreview()` | | asks `PreviewFrame` again for the hovered position: call it when a still the provider had no answer for arrives, so a pointer resting on the scrubber sees it. Nothing while nothing is hovered; UI thread |
| `ChapterMarks` | empty | where chapters start; cuts the scrubber into pieces |

Keys: Space, K, Enter on the picture or the media play/pause key play/pause (media play and pause
each do theirs), Left/Right and J/L seek, fast-forward and rewind as J/L, Up/Down volume, M mute, F
full screen, Home/End, 0–9 jump to that tenth. Media stop, next and previous are the app's to bind.

**Tab goes through the bar**, hidden or not: the focus shows it, and it stays while a control in it has the focus
from the keyboard or a screen reader. Escape there gives the focus back to the picture and goes no further, and
the bar goes after its delay; the next Escape is the app's. After a click in the bar nothing stays: it goes as the
pointer rests, the focus goes to the picture with it, and Escape is the app's at once.

On a D-pad (`Window.ArrowKeysMoveFocus`) Up/Down from the picture go into the bar instead, the arrows
walk its buttons, and Back with the controls on screen puts them away (paused too) and gives the
picture the focus; only with them away does Back go on to the app (`docs/design/TV-VIDEO.md` §2b). Enter or Space
on the speed, subtitle or audio button opens its menu, as the Menu key does; the bar stays while a
menu is open. Theme through `VideoPlayerTheme`
(`Scrim`, `Foreground`, `Accent`, `BarHeight`, …): `Theme.Dark.With(new VideoPlayerTheme
{ Accent = brand })`.

## Finding libmpv

`MpvBackend.IsAvailable` says whether a libmpv could be loaded; the constructor throws
`DllNotFoundException` when it cannot. The resolver looks, in order, at
`HULTUI_MPV_PATH` (a file, or a directory to search), the application directory,
`runtimes/<rid>/native` beneath it, then the loader's own search. Names tried:
`libmpv-2.dll`, `mpv-2.dll`, `mpv-1.dll` on Windows; `libmpv.2.dylib`, `libmpv.dylib` on
macOS; `libmpv.so.2`, `libmpv.so` elsewhere. `HULTUI_MPV_LOG=warn` forwards mpv's log to
stderr. See [ENVIRONMENT.md](ENVIRONMENT.md).

The backend sets `hwdec=auto-safe`, `keep-open=yes` and disables mpv's own OSC,
terminal and youtube-dl hooks; a trimmed build without those options is fine, they are
set best-effort. **On NVIDIA the bundled libmpv decodes zero-copy** on Windows and Linux:
NVDEC with CUDA interop, which keeps ten bits and never copies a frame through main memory
(the VO line reads `cuda[p010]`). Elsewhere on Windows it decodes on the GPU and copies
(`d3d11va-copy`), because the DirectX interops would bridge at 8 bits. On Android it decodes
zero-copy through MediaCodec and AImageReader, and copies where that will not start
(`docs/ANDROID.md`). `HULTUI_MPV_HWDEC` overrides the mode.

## Testing

`FakeMediaBackend` has no decoder, no threads and no clock. `Open` completes
synchronously to `Paused`; `Advance(wallClock)` moves playback at the current rate,
publishes every frame that falls due and ends at `Duration` — **nothing happens unless
playing**. `Raise(BackendEvent)` injects any event; `Calls` lists every command in order
(`Open(file:x.mp4)`, `Play`, `Seek(00:00:05, precise)`…); `FailNextOpenWith` scripts a
failure; `Duration = null` plays as a live stream. Frames are solid, byte `n` for frame
`n`, so a test can tell which frame the sink holds. `HoldOpening = true` stops each `Open`
at `Opening` until `FinishOpening()`, as mpv loads a file after the open (a seek or stop
before then does nothing, and the load starts at zero). Test what an app does "once loaded"
— a resume seek, a first report — against that: with the synchronous open the file has
loaded before `Open` returns, so "once loaded" and "at once" look the same.

For the real backend, `TestClip.WriteTempY4m(width, height, fps, frames)` writes a
YUV4MPEG2 clip that needs no encoder to produce; the caller deletes it. The backend
tests skip themselves when no libmpv is present.
