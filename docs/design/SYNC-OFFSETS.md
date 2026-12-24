# Subtitle and audio timing: offsets the viewer sets — design note

Status: approved by the user 2026-11-30, every recommendation taken (§6).

## 1. What and why

A subtitle file made for another cut of a film runs early or late by a fixed amount, and a soundbar
or AV receiver can put the sound behind the picture by a fixed amount too. Both are fixed by an
offset: subtitles shown some tenths of a second later or earlier, sound played later or earlier.
mpv does both at run time (`sub-delay` and `audio-delay`, seconds, positive = later), on every
platform HultUI plays video on.

The two are different in kind, which decides where each is kept (§4):
- **The subtitle offset belongs to one subtitle file.** The next film's subtitles are timed on their
  own.
- **The audio offset belongs to the room**: the TV, soundbar or receiver the sound goes through. It is
  the same for every film until the equipment changes.

## 2. Public API (HultUI.Media)

- **`BackendCapabilities.SubtitleDelay`** and **`BackendCapabilities.AudioDelay`**: new flags. A backend
  without them never sees the calls, and the player shows no control for them.
- **`IMediaBackend.SetSubtitleDelay(TimeSpan delay)`** and **`SetAudioDelay(TimeSpan delay)`**: default
  interface methods that do nothing, so a backend written against today's interface still builds.
  Positive is later, as in mpv. `MpvBackend` sets `sub-delay` and `audio-delay`; `FakeMediaBackend`
  records them for tests.
- **`MediaPlayer.SubtitleDelay`** and **`MediaPlayer.AudioDelay`** (`TimeSpan`, reactive, UI thread),
  shaped like `Rate`: the setter calls the backend; a backend without the flag keeps zero.
  - `Open` sets `SubtitleDelay` back to zero: a new file brings new subtitles.
  - `AudioDelay` stays across `Open`: it is the room's.
  - Range: subtitles ±60 s, audio ±2 s; a value outside is clamped.

No new public API in `VideoPlayer`; its controls read and write the two player properties.

## 3. The player's controls (VideoPlayer)

**No signed numbers, anywhere** (the user, 2026-11-30). A bare "+0.5" leaves the viewer guessing
whether the sound now comes half a second sooner or later, and players disagree. Every value is said
as a direction against the picture, and the slider shows which way is which:

- **The subtitle menu** (CC) gets a last item, below a separator: **"Timing…"**, with the current
  offset as its hint ("0.3 s later") when it is not zero.
- **The audio button** shows whenever the backend has `AudioDelay`, not only with two audio tracks.
  Its menu: the tracks (when more than one), a separator, **"Sync…"**, with its hint as above.
- Either item opens a **timing strip** over the bar, in the player:
  - a title ("Subtitle timing" / "Sound sync"),
  - a slider whose ends are labelled **Earlier** and **Later**, with a mark at its middle, where it is
    in sync. A D-pad's Left and Right step it (sliders already keep Left and Right on a D-pad;
    DPAD-FOCUS.md), so Left is always earlier and Right later.
  - the value in words: "Subtitles show 0.3 s later", "Sound plays 0.10 s earlier", "In sync" at zero,
  - a line from the symptom to the direction: "Words show before they are said? Move toward Later."
    and "Hear voices before lips move? Move toward Later."
  - **Reset**.
- In a player with less than 230 units over its bar (a phone on its side at a large font size) the strip is
  three rows: the title with the value beside it, the slider with **Reset** beside it, and the line from the
  symptom, which goes with less than 86 over the bar. An app's title over the picture gives way to it where the window cannot hold both
  (`VideoPlayer.IsTimingOpen`).
- Steps: 0.1 s for subtitles, 0.05 s for sound (lip sync is noticed at a few hundredths). A held key
  repeats.
- The bar stays up while the strip is open, as it does under an open menu. **Back** closes the strip
  first, then the bar, then leaves the film (TV-VIDEO.md §2b's rule).
- The strip is announced as a group with its title. Each step is announced in words
  (`Element.Announce`: "Sound plays 0.10 s later"), not left to the slider's bare number.
- **Keyboard shortcuts** on the desktop: **G** and **H** move subtitles 0.1 s earlier or later, as in
  VLC. Each press shows the strip for a moment. None for sound: VLC's J and K are taken (J seeks back).

## 4. Where Aperture keeps them

- **Sound:** one value in Aperture's settings file (`ApertureSettingsData.AudioDelaySeconds`), applied to
  every player it opens. Changing it in any film changes it for the next.
- **Subtitles:** for the film and subtitle track it was set on, in a small local file beside the
  settings (`subtitle-offsets.json`: item id, track, offset, last used; the oldest dropped past 500).
  The server has no place for it. Opening that film with that track applies it again; another track
  starts at zero.
- **Reel** keeps neither for now: a local file's subtitles are usually timed for it. Nothing stops it
  later.

## 5. Tests

- **Media tests:** the player passes each value to the backend, clamps it, resets the subtitle offset
  on `Open` and keeps the audio offset, and shows no control without the flag. The strip opens from
  each menu, steps by D-pad and by keys, resets, and Back closes it before the bar.
- **mpv:** `MpvBackendTests` reads `sub-delay` and `audio-delay` back after setting them.
- **Aperture:** the audio offset is written to and read from settings, and a film's subtitle offset
  is applied again on reopening with the same track and not with another.
- **The Shield, by hand:** a film with subtitles, stepped by the remote, heard and seen.

## 6. Questions for the user

1. **The API in §2** (two flags, two backend methods, two player properties). Recommended as written.
2. **Where each is kept (§4):** sound app-wide, subtitles per film and track. The alternative is
   keeping both only for the film being played.
3. **G and H on the desktop** (§3). Recommended.
