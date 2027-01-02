# Reader VM: hearing screen-reader checks in a Windows virtual machine

**Status (2026-12-18): built and in use.** The VM, the tools and the checks are set up (§3). The harness
has run round 22's re-hear list twice: on `d5a1b4cc` (§7.1) and, with step 24, on `ff01dc57` (§7.1.1,
22 of 23 pass; the one fail, a Files row's level, waits for round 23). It also ran three native
references (§7.2). Results go to plan 17's ledger through plan 17's session, which owns it.

Plan 17 fixes what Narrator and NVDA say about HultUI apps. Until now the user heard each fix by hand.
This plan replaces that with a Windows 11 virtual machine (VM) on the desk PC that runs both readers,
captures what they say, and checks it against expected phrases. A person hears only what a transcript
cannot decide, as one batch of short videos a round.

## 1. What the harness does

| Reader | What is captured | How | Asserted on |
|---|---|---|---|
| **NVDA** | Every speech sequence, as text, before the synthesizer gets it, with the time | A small NVDA add-on of our own, `speechSpy` (§4.2), in NVDA's developer scratchpad; NVDA's own log at the input/output level as a cross-check | The add-on's text |
| **Narrator** | Its audio | Narrator speaks into a virtual audio device in the guest; ffmpeg in the guest records it with wall-clock timestamps; Whisper (whisper.cpp, small English model) transcribes it on the host, word by word | The transcript, normalized (§5.3) |

Each check is a JSON file in `scripts/reader-vm/checks/`. A check names the app and its fixture, the
steps (keys, a mouse click, waits), and for each step what the reader must say, must not say, in what
order, and how often. The runner (`scripts/reader-vm/host/Invoke-ReaderCheck.ps1`) starts the VM,
starts the app and the reader in the guest, runs the steps, collects the speech, asserts, and writes a
result file and a short report. VM images and recordings stay in `D:\HultUI-ReaderVM\` (outside the
repo); only the scripts and the expected phrases are committed.

## 2. Design

### 2.1 The VM

- **Hyper-V, Generation 2, Secure Boot on.** 4 virtual processors, 8 GB of memory (fixed), a 64 GB
  dynamic disk (about 30 GB used), one screen at 1920 × 1080.
- **No network adapter.** The guest has no network at all: no Windows Update, no Defender cloud, no
  telemetry, and no way to reach `jellyfin.home` or any other host. Files go in and out over
  PowerShell Direct, which runs over the VM bus, not the network.
- **Windows 11 Enterprise Evaluation**, 26H2 (build 26300), from Microsoft's Evaluation Center ISO.
  Microsoft no longer offers ready-made "development environment" VMs. The evaluation's 90 days start
  only when it activates online, and this guest has no network, so it is never activated: from the
  first boot it shows "Windows License is expired" and its license monitor (WLMS) shuts it down an
  hour after each boot (measured: license status 5, "grace time expired"; `slmgr /rearm` does not
  change it). The harness lives with that: the checkpoint `ready` was made a minute after boot, the
  guest's clock stops while the VM is paused or saved, and a run restores `ready` again past 45 minutes
  of guest time (`Reset-ReaderGuest`). Activating would need a network adapter for a while, which this
  plan does not add.
- **Installed from the ISO without a person.** The host makes a second small ISO that holds
  `autounattend.xml` (with Windows' own IMAPI2 COM objects, so no extra tool), attaches both, and
  presses a key through the Hyper-V virtual keyboard for "Press any key to boot from CD". The answer
  file makes a local account, signs it in automatically at every start, and skips the out-of-box
  screens.
- **vTPM.** Windows 11 Setup wants a TPM 2.0. The host adds a virtual TPM when Hyper-V lets a
  non-elevated user make its key protector (it did, as a member of "Hyper-V Administrators");
  otherwise the answer file skips Setup's TPM check (`LabConfig`). The readers do not use the TPM.

**How a run knows the guest's time.** Before each check the runner reads the guest's performance counter and logs it
("guest up 12.3 min"); past 45 minutes it restores `ready` first. Until 2026-12-26 that restore never happened: the runner
read `[Environment]::TickCount64`, which .NET Framework does not have, and the guest's Windows PowerShell 5.1 gives nothing
for it, not an error, so every uptime was 0. A guest time that cannot be read now stops the run. Which clock stops with
the VM was measured in one guest, restored, then paused for 15 s, then saved and started again (14 s):

| Clock, in seconds | Restored | After the pause | After the save |
|---|---|---|---|
| Performance counter (used) | 29.3 | 31.0 | 32.6 |
| `[Environment]::TickCount` | 29.2 | 30.9 | 32.6 |
| Now minus `LastBootUpTime` | 29.2 | 46.0 | 61.7 |
| Hyper-V's own `Uptime` for the VM | 2.0 | 3.7 | 1.6 |

The last two are no use here: one counts the time the VM stood still, and the other starts again at each restore or start.
The restore was proven with a limit of 2.5 minutes in a copy of the runner (run `uptime-limit-low`): 0.8, 1.7 and 2.5
minutes before the first three checks, then 3.2, a restore, and 0.7 before the fourth. All five checks passed.

### 2.2 The rules the harness keeps

- **Never a window on the user's desktop.** No `vmconnect`, no remote desktop, no enhanced session.
  The host drives the guest with PowerShell Direct (`New-PSSession -VMName`), the Hyper-V virtual
  keyboard and mouse (WMI `Msvm_Keyboard`, `Msvm_SyntheticMouse`), and a small agent in the guest's
  signed-in session (§2.4). It looks at the guest's screen only through Hyper-V's thumbnail call or a
  recording made inside the guest.
- **Input goes only to the VM.** The keyboard and mouse classes take a VM; nothing here calls
  `SendInput`, `SendKeys` or a window message on the host.
- **The timing lock.** Plan 17 times runs on this machine. The harness holds the machine-wide mutex
  `Global\HultUI-timing` whenever the VM runs (not paused) and for installs, VM creation, big
  downloads, builds and transcription. It waits for the lock and never breaks it. A hold lasts under
  60 minutes; then the harness releases it and waits at least 2 minutes before taking it again. So a run that fits in
  a hold takes it twice: for the VM, and once more to transcribe all its Narrator checks (§2.6). Between
  bursts the VM is paused (`Suspend-VM`) or saved (`Save-VM`): an idle Windows guest still runs
  scans. `Use-TimingLock` in the host module does this; inside a hold of the caller's it takes no second one.
- **Fixtures only.** Apps in the guest open fixture repositories and fake data made by the harness.
  No real film, series, actor or library title appears in a check, a script, a recording or a ledger
  line, and the guest has no network to reach a real server.
- **Processes are stopped by the PIDs the harness started**, in the guest and on the host.

### 2.3 Host side (`scripts/reader-vm/host/`)

| File | What it does |
|---|---|
| `ReaderVm.psm1` | The module: timing lock, VM start/pause, PowerShell Direct session, keyboard and mouse, guest agent jobs, thumbnails |
| `New-ReaderVm.ps1` | Makes the VM from the ISO (answer file, unattended install, guest setup, a checkpoint `ready`) |
| `Install-GuestTools.ps1` | Copies NVDA, the audio driver, ffmpeg, Git and the agent into the guest and installs them |
| `Publish-GuestApps.ps1` | Publishes the apps (self-contained, win-x64) from a commit, in a detached worktree of its own, and copies them into the guest |
| `Invoke-ReaderCheck.ps1` | Runs checks: one or more JSON files, NVDA, Narrator or both. `-DebugNvda` has NVDA log why it drops an event |
| `Assert-Speech.ps1` | The assertions (§5), also usable on saved results |
| `ConvertTo-Transcript.ps1` | Cuts the guest's audio per step and runs Whisper on it |
| `New-JudgmentVideo.ps1` | Cuts a captioned clip per judgment item from a check's recording |
| `autounattend.xml` | The answer file (a template; the password is filled in at VM creation) |

### 2.4 Guest side (`scripts/reader-vm/guest/`)

- **`agent.ps1`** runs at sign-in in the guest's desktop session. PowerShell Direct runs in a
  service session with no desktop, so it cannot start a window, a reader or a screen recording that
  the person at the guest's screen would see. The agent can: it watches `C:\harness\inbox` for job
  files, runs each in the desktop session, and writes the result to `C:\harness\outbox`.
- **`setup-guest.ps1`** installs and sets up NVDA, the audio driver, ffmpeg and Git; turns off the
  lock screen, sleep, the screen saver and notifications; marks Narrator's first-run dialog
  ("Narrator updates", five pages that take the focus and are read aloud) as seen; and keeps OneDrive's window
  away (§2.7).
- **`desktop.ps1`** (dot-sourced by agent jobs): starts an app and brings it to the front, starts and
  stops the recorder, sets the resolution. Apps start with `CreateNoWindow`, so a console-subsystem
  app (the Fluent sample) opens no console window, which a reader would read and which would take the
  focus.
- **`nofocus-reference.ps1`** (`forms`, `wpf` or `win32`) is a native window with nothing focused in it
  (§7.12). Alt+F4 hides it, and it comes back by itself after five seconds.
- **`foreground.ps1`** writes down whose window has the foreground, each time it changes, for as long as a check
  runs (`foreground.jsonl` in the check's folder). §2.7 says what it is for.
- **`fixtures.ps1`** makes the fixtures (§4.2). The run copies the guest's scripts in at its start, so a change to
  them needs no new checkpoint.
- Step marks are written with the guest's clock over PowerShell Direct, so speech and audio are cut by
  the guest's own time (§5.1).

### 2.5 NVDA's speech spy (`scripts/reader-vm/nvda/speechSpy.py`)

A global plugin, loaded from NVDA's developer scratchpad (`[development] enableScratchpadDir`). It
writes one JSON line per event to `C:\harness\out\nvda-speech.jsonl`:

- `speak`: what NVDA asked to say (from `speech.extensions.pre_speech` when NVDA has it, otherwise a
  wrapper on `speech.speech.speak`);
- `synth`: what reached the synthesizer (a wrapper on the current synth's `speak`, put back when the
  synth changes);
- `cancel`: speech cut off (from `speech.extensions.speechCanceled`).

Each line has the guest's wall-clock time in milliseconds, the text parts, the command kinds (such as
`CharacterModeCommand` for a spelled character) and the priority. NVDA keeps speaking through its
normal voice (OneCore), so the judgment videos have NVDA's sound too.

### 2.6 Narrator's audio

A Hyper-V Generation 2 guest has no sound card. **VB-Audio Virtual Cable** gives it one playback
device ("CABLE Input") and one recording device ("CABLE Output") joined inside the driver. Both readers
speak to the default playback device, which is the cable. Two ffmpeg processes record, each with
wall-clock timestamps (`-use_wallclock_as_timestamps 1 -copyts`, `-t` on the input):

- **audio**: the cable's other end to `audio.mkv`, and the same audio as raw 16 kHz samples to
  `live.raw` as they come;
- **video**: the screen (`gdigrab`, 10 frames a second, scaled to 1280 × 720) to `video.mkv`.

One process for both lost a third of the speech: encoding the screen starved the audio input
("real-time buffer too full, frame dropped"). Both stop with Ctrl+C, so each file is whole.

A Narrator step waits until the cable has been quiet for `quietMs` (the tail of `live.raw` below
−45 dB, or no new samples: the cable sends nothing while nothing plays), at most `maxWaitMs`, as an NVDA
step waits for its spy to go quiet. After the run, `ConvertTo-Transcript.ps1` decodes `audio.mkv` once
to a 16 kHz WAV whose first sample is the audio's start time, cuts each step from it (exact to the
sample; a seek in the Matroska file landed seconds off), and runs Whisper on the host (holding the
timing lock) on each step that is louder than −45 dB.

The runner takes the lock once for all the Narrator checks of a run, and gives it back between two of them only when the
hold has used its 55 minutes. Until 2026-12-26 each check took its own hold, and so waited out the lock's 2-minute gap
before 6 to 20 seconds of work: `first-check-many` spent 8 minutes waiting to transcribe four checks. The same four
recordings, transcribed again in one hold, took one wait and 28 seconds, and all 16 steps came out the same. The gap
itself is unchanged. `ConvertTo-Transcript.ps1 -RunDir <a check's folder>` still works alone and then takes the lock itself.

### 2.7 The app keeps the foreground

A check proves something only while its app has the foreground: the keys go to whichever window does. Until
2026-12-25 the first check of a Narrator run often proved nothing. A few seconds after the app started, Narrator said
"pane", the app's title bar went grey, and no key arrived.

**It was OneDrive.** The checkpoint `ready` was made a minute after the first sign-in, while OneDrive's own setup was still
running. After each restore the setup goes on, and about 45 s later (up to two minutes when the guest is busy) it starts
`OneDrive.exe /setautostart /background`, which opens an empty window of 15 × 15 pixels in the top left corner, with no
title, and gives it the foreground:

| Uptime | What the guest's log has (the plain Win32 reference in front, no reader) |
|---|---|
| 29.2 s | The checkpoint is restored; `OneDriveSetup` is among its processes |
| 40.5 s | The app has the foreground |
| 73.3 s | `OneDrive` starts |
| 74.2 s | `OneDrive` has the foreground: class `OneDriveReactNativeWin32WindowClass`, no title |

What a check lost depended on when that came. The recordings show it, since OneDrive's icon comes to the notification
area at the same moment:

| Run, its first check | OneDrive came | The check |
|---|---|---|
| `narrator-tab-2`, `-4`, `narrator-tab-fix-narrator` | as the app started, or in the seconds after | no key reached the app |
| `narrator-tab-fix-narrator-2` | 6 s after the launch | the one letter did not reach the app, and yet the check **passed**: Narrator says a letter that is typed, whoever gets it |
| `narrator-tab-3` | in the middle, after the output | the keys arrived, but Narrator had left the text |
| `narrator-tab-fix-final` | after the last key | usable |
| `first-check-control` | 6 s before the app started | usable |

The first check of an NVDA run can lose its keys the same way; no such recording was looked at.

**What the harness does now:**

- **OneDrive's window does not come.** Its policy `DisableFileSyncNGSC` is set as a run starts, and in
  `setup-guest.ps1` for the next checkpoint. The setup still starts OneDrive, which opens no window and ends.
- **A loss is noticed.** `guest/foreground.ps1` writes down each change of the foreground. If any other process has it
  between the app's launch and the check's end, the runner names that process, keeps what it recorded in a
  `…-lost-<time>` folder, and starts the check again. A check that loses the foreground twice fails, and the report
  says that its steps prove nothing.
- **A check that leaves its app on purpose says so.** `"alsoInFront": ["explorer"]` names the processes it goes to,
  such as the task bar with Win+B or Win+T. Without it the check counts as lost. While the app starts, even such a check
  may have only its app in front; after that, a loss to one of the named processes goes unseen.

**Checked on 2026-12-25 and 26.** The only losses were those made on purpose:

| Run | What ran | Result |
|---|---|---|
| `first-check-fresh` | Five first checks, `ready` restored before each: four in Narrator, one in NVDA. In three of them the keys came about 110 s after the restore | Every key arrived |
| `first-check-terminal` | The two terminal checks in Narrator only, with NVDA's counts from another run | Both pass |
| `first-check-nvda` | The same two in NVDA | Both pass |
| `first-check-restart` | A check that opens the Start menu | Noticed, started again, failed; the report names `SearchHost` |
| `first-check-also` | A check that goes to the task bar, with `alsoInFront` and without | With it: pass. Without: started again, failed; the report names `explorer` |
| `guard-tray` | `checks/tray.json` in both readers | 14 of 14 pass. Beside the app only `explorer` came to the front: the task bar, the overflow window and the desktop. The icon's menu is the app's own window |
| `guard-nofocus` | `checks/nofocus.json` in both readers | 7 of 8 pass, no loss; beside the app came `explorer` and `SearchHost`. `nofocus-fluent` in NVDA fails for another reason: the Alt+Tab step wants the title once, and NVDA said the switcher's entry before it (§7.12) |

## 3. Setup

### 3.1 What the user approves or does

1. **Downloads** (into `D:\HultUI-ReaderVM\downloads\<one folder each>`), 8.9 GB:

   | File | Source | Size |
   |---|---|---|
   | `26300.9457…CLIENTENTERPRISEEVAL_OEMRET_x64FRE_en-us.iso` | Microsoft Evaluation Center | 8,225,329,152 bytes |
   | `nvda_2026.3.2.exe` | download.nvaccess.org | 70,215,952 bytes |
   | `ggml-small.en.bin` | huggingface.co/ggerganov/whisper.cpp | 487,614,201 bytes |
   | `whisper-bin-x64.zip` (whisper.cpp b5907) | github.com/ggml-org/whisper.cpp | 9,168,428 bytes |
   | `VBCABLE_Driver_Pack46.zip` | download.vb-audio.com | 1,324,680 bytes |
   | `ffmpeg-9.1-essentials_build.zip` | gyan.dev | 119,467,219 bytes |

   Git for the guest (Junction runs `git`) is copied from the host's own `C:\Program Files\Git`.
2. **Hyper-V**, in an elevated PowerShell (Claude's shell is not elevated):

   ```powershell
   Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All -NoRestart
   Add-LocalGroupMember -SID S-1-5-32-578 -Member "$env:USERDOMAIN\$env:USERNAME"
   ```

   The second line adds the account to "Hyper-V Administrators", so the harness needs no elevation
   later.
3. **A reboot**, at a time the user picks, after plan 17's session says no step is mid-run.

### 3.2 What the harness does after the reboot

```powershell
pwsh -File scripts/reader-vm/host/New-ReaderVm.ps1          # 5.5 min measured, holds the timing lock
pwsh -File scripts/reader-vm/host/Install-GuestTools.ps1    # NVDA, cable, ffmpeg, Git, agent: 2.6 min
pwsh -File scripts/reader-vm/host/Publish-GuestApps.ps1 -Commit <sha>   # about 2 min
pwsh -File scripts/reader-vm/host/Invoke-ReaderCheck.ps1 -Checks known-good -Reader both -Build <sha10>
pwsh -File scripts/reader-vm/host/Invoke-ReaderCheck.ps1 -Checks round22 -Reader both -Build <sha10>
```

`Install-GuestTools.ps1` ends with a checkpoint named `ready`; each run restores it, so one run cannot
leave state for the next.

### 3.3 The guest's account

A local account `reader`, made by the answer file. Its password is random, made at VM creation and kept
in `D:\HultUI-ReaderVM\vm\guest-credential.xml` (DPAPI, readable only by the user's account). It is a
test value for a VM with no network.

### 3.4 Rebuilding

Delete the VM and its folder, then run §3.2 again. The downloads stay.

## 4. Driving the apps

### 4.1 Input paths

- **Keys** go through the Hyper-V virtual keyboard (`Msvm_Keyboard.PressKey`, `ReleaseKey`,
  `TypeKey`), which the guest sees as a hardware keyboard: no injected-key flag, real scan codes, the
  same path as a person's keyboard. (NVDA 2026.3 handles injected keys too, `handleInjectedKeys`, but
  Narrator's and Windows' own key handling are not promised to.) NVDA's numpad commands (desktop
  layout, such as numpad 2 "report the current character") go as the numpad's own scan codes
  (`TypeScancodes`, no E0 prefix), with NumLock turned off at the start of a run, so Windows sees the
  numpad key and not the arrow of the same name.
- **A step's keys** are `keys`, or `nvdaKeys` / `narratorKeys` where the readers' own commands differ
  (numpad 2 in NVDA, Narrator + Comma in Narrator); a step with `readers` runs for those readers only.
  A step whose path has an unknown length (Tab until a button) has `repeatUntil`: in NVDA the runner
  presses its keys until NVDA says the phrase, at most `max` times; Narrator, whose speech is only known
  after the run, presses them as many times as NVDA needed. So such a check needs NVDA's count: a
  Narrator-only run without one is refused before the VM starts. Use `-Reader both`, or `-RepeatsFrom <run>`
  with a run that had NVDA. (Before, it pressed the keys `max` times, which put Narrator somewhere else than
  the check says and cut off its speech.)
- **The mouse** goes through `Msvm_SyntheticMouse` (absolute position, then a button), which the guest
  also sees as hardware. A check gives the point in pixels from the app window's top-left corner
  (`"of": "window"`); the runner reads the window's rectangle in the guest when it starts the app
  (`app.json` in the check's folder).
- **Apps start** from the agent with their own command lines: Junction with fixture repository paths
  and a fixture settings file, Meridian on an empty store, the Fluent sample as is. Each starts at
  1440 × 900 with the software renderer (the guest has no GPU; HultUI falls back to it on its own).

### 4.2 Fixtures

`scripts/reader-vm/guest/fixtures.ps1` makes, in the guest:

- `C:\fixtures\repos\alpha`, `beta`, `gamma`: small git repositories with nested folders (for row
  levels), a modified file `x.txt` with one line added and one removed, an untracked file, and a few
  commits by "Fixture Author".
- A Junction settings file with two workspaces, "Work" (alpha, beta) and "Play" (gamma), so the sidebar
  has groups to count within.
- `C:\fixtures\repos\delta`: 64 files at its root, every one modified, so the Files list and the Changes
  list each hold more rows than a list realizes at once; a second settings folder,
  `C:\fixtures\config-many`, opens it. A check picks it with its own `env`.
- `epsilon` (opened by `config-staged`): as `delta`, with `f01.txt` to `f03.txt` staged, so the Changes
  view has two sections of rows, 3 and 61. `zeta` (`config-untracked`): as `delta`, with an untracked
  `new.txt`, the last of 65 rows.

No fixture names a real person, film, series, actor or library.

## 5. What a check asserts, and why

### 5.1 Cutting speech into steps

Before each step the runner reads the guest's clock over PowerShell Direct (the step's mark), then
sends the step's input, then waits until the reader has been quiet for the step's `quietMs` (NVDA: no
new `speak` or `synth` line for 1.2 s; Narrator: the cable's live samples below −45 dB, or none coming,
§2.6), at most `maxWaitMs` (NVDA 10 s, Narrator 20 s). Speech between a
step's mark and the next mark belongs to that step. Both clocks are the guest's, so the host's clock
and PowerShell Direct's latency do not matter.

The first mark, `launch`, is written before the app starts (since 2026-12-25). It used to be written once
the app was in front, and a reader had said its window by then: the reports showed nothing for a launch
that was announced.

### 5.2 The assertions

Each step may have:

| Field | Passes when | Why |
|---|---|---|
| `announced: true` | the step's speech is not empty | A fix that moves the reader's focus must be heard (finding 1) |
| `announced: false` | the step's speech is empty | A move that must stay silent, such as a no-op key |
| `says: ["…", "…"]` | each phrase is found, in this order | Exact words and their order: name before status (finding 6) |
| `saysNot: ["…"]` | no phrase is found | A word that must be gone: "new line" after one typed character (finding 2), "not selected" on sidebar rows (finding 7) |
| `once: ["…"]` | each phrase is found exactly once | No repeats: "Menu bar" said once, not "Menu bar, menu bar" (finding 3a) |
| `atMostOnce: ["…"]` | no phrase is found twice | A phrase a reader may leave out but must not repeat: NVDA's "Application menu bar" |
| `judgment: "…"` | never decides; the step is cut into a video with this caption | Natural, wordy, too slow, cut off (§6) |

A check passes when every assertion of every step passes. The result file keeps the speech of every
step, so a failure shows what was said instead.

### 5.3 Matching

- **NVDA:** the step's text parts are joined with spaces, lower-cased, and runs of white space and
  punctuation made one space. A phrase matches when its normalized words appear as a contiguous run.
- **Narrator (transcript):** the same, plus spoken forms: digits and number words are made the same
  ("1 of 3" = "one of three", "23rd" = "23", "9.30am" = "9.30 am"), "dot" and "." are made the same, and a phrase may list alternatives
  (`"x.txt|x dot txt"`) for what Whisper writes. A phrase matches when its words appear in order with
  at most one word's difference for phrases of four or more words. Whisper gets the app's vocabulary as
  its prompt.
- **A phrase that is missing is listened for twice.** The prompt can also make Whisper write a line nobody said: a
  launch clip that says "leave the terminal, control shift L" came out as "Go to the top, and go to the top…" (run
  `narrator-tab-fix-final`). When all that is wrong with a step is a wanted phrase that was not heard, its clip is
  transcribed again without the prompt. That text counts only when it passes everything the step asks; the report
  shows both. A phrase that must not be heard, and was, gets no second try. In `first-check-fresh` one launch clip was
  "Now, let's go to the next step" with the prompt, and the terminal's own words without it.
- **Order** is checked on the first match of each phrase after the previous phrase's match.

### 5.4 Proving the harness

Every assertion type is proven both ways on today's code:

- **Known good** (`checks/known-good.json`): reads that the user heard right on 2026-12-07 — a menu
  opened from the Fluent menu bar reads its first item, Down reads the next and not the last, Escape
  moves the reader back; typing a second character in a field says no "new line". Both pass in both
  readers on the build before the fixes (run `known-good-b950`).
- **Known bad** (`checks/round22.json` on today's code): the round 22 checks are written as the *fixed*
  expectation, so on today's code each must fail, and fail on the finding's words: "new line" after the
  first character (2), Narrator's "Menu bar, menu bar" (3a), a click-away menu close that moves nothing
  (1), "Files pane" (4), the status letter first (6), "not selected" on sidebar rows (7), flat counts
  (8), and "level 1" on a deep Files row (5). After plan 17's fixes the same file must pass.

The runner's own self-test (`Assert-Speech.ps1 -SelfTest`) runs every assertion on saved speech, both
passing and failing, without a VM.

## 6. Judgment items

Anything a transcript cannot decide: whether a phrase is natural, wordy, too slow, or cut off before it
is heard. A step marked `judgment` is cut from the check's recording (screen and audio: 8 s before the
step's mark for context, the step, 3 s after; under a minute an item) with a caption that names the
check, the reader and what to listen for. The clips of one round go to the user in
one batch with SendUserFile, never one a fix.

## 7. The round 22 re-hear list

After plan 17's steps 10 and 11 land, the harness publishes the apps from a detached worktree of its own
at the commit plan 17's session names, and runs `checks/round22.json`:

| Check | Finding | App | Steps | Expected after the fix |
|---|---|---|---|---|
| `first-character-meridian` | 2; step 10 (a), step 24 (b) | Meridian (the new-collection card's name field) | Ctrl+N, type `h`, read the current character (NVDA numpad 2, Narrator + Comma), End, read it again | After `h`: says "h" (NVDA not "new line" or "blank"). Since step 24, the native answer (§7.2): NVDA reads "blank" as the character at the end, and on End; Narrator's "h, new line" is WPF's answer too, and its reads at the end are recorded, not asserted |
| `menubar-name-fluent` | 3a; step 10 (c), step 24 (c) | Fluent | F10 to the menu bar | Since step 24: Narrator "Application menu bar" once, then "File, menu item, collapsed", "menu key alt + f" (judgment: natural?); NVDA "File collapsed Alt+ f", "Application menu bar" at most once |
| `click-away-menu-fluent` | 1; step 10 (b) | Fluent | Alt+F, click empty space; then F10 and Escape with nothing focused | The window's title, "Fluent Sample" (Narrator: "Fluent Sample, window"), not the closed item; Escape from the bar with nothing focused says the title too |
| `password-field-junction` | 3b; step 10 (e), step 24 (d) | Junction (Options, GitLab accounts, the token field of "Add self-managed host") | Ctrl+P, "gitlab accounts", Enter, Tab to the button, Enter, Tab to the token field, type `abc`, Backspace | Since step 24, the native answer (§7.2): named by its label, "Personal access token, edit" (NVDA "… edit protected blank"), not the placeholder; "star" (NVDA) or "hidden" (Narrator) per key; Backspace NVDA "circle", Narrator silent (judgment: Backspace as a native box). No "password": no native says it. Not on the user's list: checked because steps 10 and 24 changed it |
| `junction-rows-of-64` | 4, 6; step 10 (d), step 24 (a) | Junction on `delta` | 7 (the view's list takes the focus), End; 4, End, Home | "1 of 64", then "64 of 64", in each; not "of 35" or "of 32" (Files), "0 of 0" or "of 66" (Changes: the section headers are no rows). NVDA's Changes row: "f01.txt, modified, 1 added, 1 removed, 1 of 64" |
| `junction-rows-staged` | 6; step 24 (a) | Junction on `epsilon` | 4, Down ×3, End | Each section counts its own rows: "1 of 3" to "3 of 3", then "f04.txt … 1 of 61", End "61 of 61" |
| `junction-rows-untracked` | 6; step 24 (a) | Junction on `zeta` | 4, End | "1 of 65"; End "new.txt, untracked, 65 of 65" |
| `junction-lists` | 4; step 11 (a) | Junction | 7 (Files), then 4 (Changes): the view's list takes the focus | The list named ("Files", then "tree view" or "list"); says not "pane" |
| `junction-changes-rows` | 6; step 11 (b) | Junction | 4 (the view's row, `x.txt`), Up to `notes.txt` | The file's name, then "modified" or "untracked" (step 11: "x.txt, modified, 1 added, 1 removed"); not the status letter first, not a button (judgment: natural, not wordy?) |
| `junction-sidebar` | 7, 8; step 11 (c), (d) | Junction | Shift+Tab until "Workspaces and repositories" (alpha, the active row), then Down, Up, Up into the workspaces (Play), Down | No "selected" state on any row; "alpha, active"; counted within a group ("2 of 2", never "of 4"); NVDA names the group entered ("Workspaces", "Repositories in Work") (judgment: the group names natural?) |
| `junction-diff-tab` | questions 94, 98; step 11 (e), (f) | Junction (Changes, a row's diff) | Tab until "Diff list", then Tab three times | The header's icon buttons named without key hints ("Fullscreen diff", no "F11"); after the list, Tab says "Collapse", then the repository, then "Fetch", never a line of the diff (judgment: the names natural?) |
| `junction-files-level` | 5; a11y-row-level | Junction | Into a nested folder | "level 2" and "level 3" two and three deep. Expected to fail at `b21466f2`: rows are flat siblings in the tree, so every row says "level 1"; run to confirm |

The words each check expects come from the step agents' reports of what each reader should now say,
relayed by plan 17's session. The key paths (which key reaches which list) were confirmed on the
build before step 10 (`b950c0e0`, runs `round22-b950`, `r22-junction-b950-nvda` and
`r22-junction-b950-narrator`), where every check fails on its finding's words: the baseline. The first
run there showed Tab from a view's first row goes to the next button, not into the list, so the Junction
checks start from the row the view gives the focus to. The whole list runs on `d5a1b4cc` (plan 17's
branch with steps 10 and 11, and steps 15, 17 and 23, which should not change what readers hear). Vesper's viewer and diff (step 11 (e) changed their Tab too) are not in the VM's apps and are
not checked here.

Results go to plan 17's session (with the result file's path), which records pass or fail in the
plan 17 ledger.

### 7.1 Results on `d5a1b4cc` (2026-12-18, runs `round22-d5a1` and `r22-changes-rows-d5a1`)

| Check | NVDA | Narrator | What was heard where it failed |
|---|---|---|---|
| `first-character-meridian` | pass | **fail** | Narrator "h, new line" after the first letter (NVDA now reads "h" as the current character) |
| `menubar-name-fluent` | pass | **fail** | Narrator says no "menu bar" at all now: "File, menu item, collapsed, one of three" (before: twice) |
| `click-away-menu-fluent` | pass | pass | |
| `password-field-junction` | pass | **fail** | Narrator: the token field's name, then "edit"; no "password". Typing says "hidden"; NVDA "protected", "star", Backspace silent |
| `junction-rows-of-64` | **fail** | **fail** | Files pass ("1 of 64", "64 of 64"); Changes say "3 of 66" and "66 of 66": the two section headers ("Staged · 0", "Changes · 64") count as rows |
| `junction-lists` | pass | pass | |
| `junction-changes-rows` | pass | pass | (the first run went Down from the last row; the rerun goes Up to `notes.txt`, "notes.txt, untracked") |
| `junction-sidebar` | pass | pass | |
| `junction-diff-tab` | pass | pass | |
| `junction-files-level` | fail, as expected | not run | every row "level 1" |

The three Narrator failures were transcribed again without Whisper's vocabulary prompt, with the same
words; their clips went to the user with the judgment items.

### 7.1.1 Results on `ff01dc57`, with step 24 (2026-12-18, run `round22-ff01`)

The whole list again, with step 24's expectations (§7 table) and two new Changes checks: 22 of 23 runs
pass. The one fail is `junction-files-level`, as expected (every row "level 1"; round 23 adds the API).
Every check that passed on `d5a1b4cc` still passes.

| Check | NVDA heard | Narrator heard |
|---|---|---|
| `first-character-meridian` | "h"; read current character "blank"; End "blank"; again "blank" | "h, new line"; read "H"; End nothing; again "h" (not asserted) |
| `menubar-name-fluent` | "File collapsed Alt+ f 1 of 3" (no bar name) | "Application menu bar, file, menu item, collapsed, one of three, menu key alt plus F" |
| `password-field-junction` | "Personal access token edit protected blank"; "star" ×3; Backspace "circle" | "Personal access token, edit"; "Hidden" ×3; Backspace nothing |
| `junction-rows-of-64` | Files "1 of 64", "64 of 64"; Changes "f01.txt, modified, 1 added, 1 removed 1 of 64", End "64 of 64", Home "1 of 64" | the same counts |
| `junction-rows-staged` | "1 of 3", "2 of 3", "3 of 3", Down "f04.txt … 1 of 61", End "61 of 61" | the same |
| `junction-rows-untracked` | "1 of 65"; End "new.txt, untracked 65 of 65" | the same |

Crossing from the staged rows into the unstaged ones, neither reader says which section the row is in:
f03 and f04 both read "modified", and only the count restarts. The clips held for round 23's batch are in
`D:\HultUI-ReaderVM\judgment\round23-held\`.

### 7.2 Native references

Before plan 17 changes a control for a Narrator-only failure, it asks what Narrator says for the native
control, so HultUI matches native rather than a guessed phrase. `checks/native-reference.json` runs the
same moves on `guest/native-reference.ps1`: a Windows Forms form in Windows PowerShell 5.1 (.NET
Framework), no HultUI, with a `MainMenu` (a real Win32 menu bar: File, Edit, View), an empty "Name"
`TextBox` (a Win32 EDIT named by its label) and a "Token" `TextBox` with `UseSystemPasswordChar`
(ES_PASSWORD).

A step with `"dump": true` saves an Inspect-style dump of the focused element and its ancestors
(`guest/uia-dump.ps1`, `stepNN-<name>-uia.txt` in the check's folder), through UIA's own COM client,
which is what Narrator uses: name, control type, localized control type, class, framework, provider,
IsPassword, the Value pattern's value (or "not supported"), the patterns, and the MSAA name, role and state
from the LegacyIAccessible pattern. The HultUI counterparts in `round22.json` dump at the same steps, so
the two can be compared line by line.

Three native references, because the frameworks reach UIA differently: **Windows Forms**
(`native-reference.ps1`) and **plain Win32** (`win32-reference.ps1`, CreateWindowEx: the system's EDIT and
menu bar) both reach Narrator through UIA's MSAA proxy, whose edits have no Text pattern; **WPF**
(`wpf-reference.ps1`) has providers of its own, and its TextBox has the Text pattern, as HultUI's TextInput
has. The plain Win32 window's title read "W" in that run (its window procedure was the ANSI one; fixed
since); nothing else depends on it.

**What was heard (2026-12-18; runs `native-ref-d5a1`, `win32-ref-d5a1`, `wpf-ref-d5a1`; HultUI at
`d5a1b4cc`).** Narrator:

| Move | Windows Forms | Win32 | WPF | HultUI |
|---|---|---|---|---|
| F10 to the menu bar | "Application menu bar, file, menu item, menu key alt + f" | the same | "File, menu item, collapsed, menu key alt + f, menu" | "File, menu item, collapsed, one of three" |
| First letter `h` in the empty field | "H" | "H, H" | "h, new line" | "h, new line" |
| Read the current character | Whisper: "Cap'n" (undecided) | "H" | nothing | "H" |
| End | nothing | nothing | nothing | nothing |
| Tab to the password field | "Token, edit" | "Token, edit" | "Token" | "glpat-… (paste), edit" |
| Type `abc` | "Hidden, hidden, hidden" | the same | the same | the same |
| Backspace | nothing | nothing | nothing | nothing |

NVDA:

| Move | Windows Forms | Win32 | WPF | HultUI |
|---|---|---|---|---|
| F10 to the menu bar | "File subMenu Alt+ f" | the same | "File collapsed Alt+ F" | "File collapsed 1 of 3" |
| First letter `h` | "h" | "h" | "h" | "h" |
| Read the current character (numpad 2) | "blank" | "blank" | "blank" | "h" |
| End | "blank" | "blank" | "blank" | "h" |
| Tab to the password field | "Token edit protected blank" | the same | "Token edit protected T blank" | "glpat-… (paste) edit protected" |
| Type `abc` | "star star star" | the same | the same | the same |
| Backspace | "star" | "star" | "circle" | nothing |

**What it means for round 22's three Narrator failures:**

- **First character (2):** Narrator's "h, new line" is what it says for a native edit with the Text
  pattern (WPF); only edits without one (Windows Forms, Win32) say "h" alone. HultUI matches WPF. In NVDA,
  every native edit reads "blank" as the character at the end of the text, where HultUI now says the last
  character (step 10 (a)).
- **Menu bar (3a):** Win32 names its bar "Application" and Narrator says "Application menu bar" once; WPF's
  bar is a "Menu" with an empty name, and Narrator says "menu" after the item. HultUI's bar (MenuBar, no
  name, not keyboard focusable, MSAA state 0) is not announced at all.
- **Password (3b):** no native password box makes Narrator say "password": Narrator says the name and
  "edit", then "hidden" per key, as HultUI does. The difference is the name: HultUI's field is named by its
  placeholder ("glpat-… (paste)"), a native one by its label. The check's "password" expectation was wrong.

`host/Compare-UiaDumps.ps1` puts the dumps side by side (`D:\HultUI-ReaderVM\runs\uia-compare-d5a1.md`).
Where HultUI differs from every native control: the menu bar's Name, AutomationId, IsKeyboardFocusable
and MSAA state; the menu item's AccessKey and the Invoke pattern (WPF has no Invoke either); HelpText,
ClassName and FrameworkId not supported anywhere; and the password field's Value, which is "" where Win32
and Windows Forms say "not supported" and WPF fails the call.
### 7.3 Headings, native and HultUI's (plan 25, step 1.5a)

`checks/headings-native.json` asks what the readers do with a heading in a native window before HultUI gives
any. The window is `guest/winui-reference`: Windows' own XAML (`Windows.UI.Xaml`, the controls WinUI 2 has)
in an unpackaged program, with TextBlocks that have `AutomationProperties.HeadingLevel` 1, 2, 3 and 2, a
`RichEditBox` with Heading 1 and Heading 2 paragraphs, and a `ContentDialog` with a title. It is built only
when asked for: `Publish-GuestApps.ps1 -Apps winui`. A step with `"dumpTree": true` saves the window's whole
UIA tree with each element's HeadingLevel. `checks/headings-fluent.json` makes the same moves on the Fluent
sample's Rich text page.

**What UIA has for the native ones.** A heading is a Text control with HeadingLevel 80051 to 80053; every
other element answers 80050 (none). The dialog's title has 80050 too. The `RichEditBox` supports no StyleId
or StyleName, so nothing in its text says what is a heading.

**What was heard (2026-12-22; runs `headings-native-1` and `headings-fluent-1` to `-3`).** Narrator:

| Move | WinUI | HultUI |
|---|---|---|
| Scan mode, `h` (next heading) | "Sales, heading level 2" | "Editor, heading level 2" |
| `h` again | "By region, heading level 3" | Into the editor: "Meeting notes, heading level 1, press space to edit", then its three others, then out to "As Markdown, heading level 2" |
| `1` or Shift+`1` (a heading of level 1) | "Reports, heading level 1" | "Rich text, heading level 1" |
| Up from the text below to the heading | "Heading level 1, reports" | not asked |
| Narrator+F6 (the list of headings) | "Reports, heading level 1, 1 of 4" | "Rich text, heading level 1, 1 of 7": the page's three and the editor's four |
| The caret onto a level 2 heading in the rich text | "Decisions" | "Heading level 2, decisions" |
| The dialog opens | "Delete the report. Window, cancel, button. It cannot be undone. Delete, button" | not asked |

NVDA:

| Move | WinUI | HultUI |
|---|---|---|
| Object navigation onto a heading | "Reports" | not asked |
| Report the current object (numpad 5) | "Reports text read only" | not asked |
| `h` | nothing | nothing |
| Ctrl+Home onto a level 1 heading in the rich text | "Meeting" | "heading level 1 Meeting notes" |
| The caret onto a level 2 heading there | "Decisions" | "heading level 2 Decisions" |
| The dialog opens | "Delete the report? dialog Delete the report? It cannot be undone.", "Cancel button" | not asked |

**What it means.**

- **NVDA has no headings in a native window**: no keys for them (they are its browse mode's, for documents),
  and no level in what it says. HultUI can only match that. Its users hear levels in the rich text editor.
- **Narrator has both**, from HeadingLevel alone. A Text control with that property is all WinUI gives, so it
  is all HultUI gives.
- **Its heading key needs more in an editor.** It finds a heading in the text by StyleId, focuses the editor
  and places the caret at the heading with TextRange.Select. HultUI refused Select, so the key was silent
  there and stayed in place: "As Markdown", after the editor, could not be reached. A traced build showed the
  refused Select as Narrator's last call (run `trace-15a-2`); with Select answered the key goes through all
  four headings and on, and Shift+`h` back. Check `fluent-heading-walk` keeps it so.
- **Rich text:** HultUI's editor gives UIA's StyleId as Word does, which WinUI's `RichEditBox` does not.


### 7.4 A form's fields, native and HultUI's (plan 25, step 1.5b)

`checks/fields-native.json` asks what the readers do with a native field that has a label, is required, or is
invalid with a message: `guest/winui-reference --form` (app `winui-form`), the same XAML as in 7.3. It has a
message in each of the three places UI Automation has for one: HelpText, an element behind DescribedBy, and
FullDescription. `checks/fields-fluent.json` makes the same moves on the Fluent sample's Form page. `dumpTree` now
also prints LabeledBy, IsRequiredForForm, IsDataValidForForm, HelpText, FullDescription and DescribedBy.

**What UIA has for the native ones.** Every element answers IsRequiredForForm (false) and IsDataValidForForm
(true). A field with LabeledBy has the label's text as its Name. HultUI's tree is the same, field for field.

**What was heard (2026-12-22; runs `fields-native-1`, `fields-fluent-1`).** Tab to each field, WinUI's:

| Field | NVDA | Narrator |
|---|---|---|
| Required | "Email address edit required blank" | "Email address, edit, required" |
| Invalid, message in HelpText | "Postcode edit invalid entry Enter five digits. 12" | "Postcode, edit, 12, enter five digits, invalid" |
| Invalid, message behind DescribedBy | "Phone edit invalid entry abc": **no message** | "Phone, edit, abc, enter only digits, invalid" |
| Invalid, message in FullDescription | "Reference edit invalid entry Enter the number on the letter. x" | "Reference, edit, x, enter the number on the letter, invalid" |
| Dropdown, required and invalid | "Country combo box collapsed required invalid entry Choose a country." | "Country, combo box, collapsed, choose a country, required, invalid" |
| Check box, required and invalid | "Terms check box not checked required invalid entry Accept the terms." | "Terms, checkbox, unchecked, accept the terms, required, invalid" |
| Turns invalid as "x" is typed in it | "x", "Enter your age in years." | "x" |
| Turns valid again on Backspace | "x" | "x" |

**HultUI's fields are read in the same words**, by both readers, with one difference: Narrator says "Country, combo
box, **read only**, collapsed". HultUI's dropdown gives its choice through the Value pattern, which is read-only;
WinUI's has no such pattern. Every named dropdown was read so before this step.

**What it means.**

- **The message belongs in HelpText.** It is read by both, needs no element, and NVDA says a changed one while the
  user types in the field. DescribedBy is lost on NVDA.
- **Nobody says "invalid" at the moment a field turns so.** NVDA says the message, Narrator nothing until the
  focus comes back. HultUI adds no announcement of its own to that.

**With `Field` (plan 25, step 2.2; run `fields-2.2-4`, 2026-12-24)** the page is read in the same words. Two moves are new,
in the check `fluent-form-new-errors`:

| Move | NVDA | Narrator |
|---|---|---|
| Leave a field whose value is then found wrong | the next field, then "Nickname: Use letters only." | the same |
| Send a form that has errors | "Email address edit required invalid entry Enter an address with an @. blank" | "Email address, edit, enter an address with an @., required, invalid" |

NVDA said the first message twice before the Windows bridge stopped telling the words of a field the focus is leaving.

### 7.5 Links in a text (plan 25, step 2.3)

`checks/links-fluent.json` tabs through the two links of the label at the end of the Fluent sample's Form page, and to
the link in the document of its Rich text page, with Read only on. Enter opens one of them, which the page announces.

**What was heard (2026-12-23):**

| Step | NVDA | Narrator |
|---|---|---|
| Tab to the first link of a label | the label's whole text, then "terms of use link" | "link, terms of use" |
| Tab to the next | "privacy policy link" | "link, privacy policy" |
| Enter | "Opened the privacy policy" | the same |
| Shift+Tab from the first link | the field before the label | the same |
| Shift+Tab to the read-only document's link | "a link to the docs link" | "link, a link to the docs" |
| Shift+Tab once more | the document: "edit read only heading level 1 Meeting notes" | "edit, read only, meeting notes" |

NVDA reads the text round a link as the focus comes into it, as it reads any named thing round the focus (a toolbar's
"Formatting grouping"), and not again between its links.

### 7.6 A diagram's edges (plan 25, step 3.5b)

`checks/edges-lattice.json` steps through the edges of a node in Lattice, on an assembly every Windows has
(`Microsoft.Activities.Build.dll`). Lattice is built only when asked for: `Publish-GuestApps.ps1 -Apps lattice`.

**What was heard (2026-12-24):**

| Step | NVDA | Narrator |
|---|---|---|
| Shift+Tab to a node | "Expressions, namespace, 1 type, not selected, To: Utilities, 4; Validation, 3; SR, 3; FxTrace. 2 of 8" | "expressions, namespace, one type, two of eight" |
| Shift+Right | "To Utilities, 4 link Edge 1 of 4. calls" | "link, to utilities, four, edge one of four, calls" |
| Shift+Right | "To Validation, 3 link Edge 2 of 4. calls, uses" | "link, to validation, 3, edge 2 of 4, calls, uses" |
| Enter | "Validation, namespace, 3 types", its edges, "3 of 8" | "validation, namespace, three types, three of eight, selected" |
| Shift+Right | "From Expressions, 3 link Edge 4 of 4. calls, uses" | "link, from expressions, three, edge four of four, calls, uses" |
| Escape | the node again | the node again |

Narrator does not say a list item's description, where a node's edges are, so the steps are how its user hears them.

### 7.7 Tables, native and HultUI's (plan 25, step 3.2)

`checks/tables-native.json` asks what the readers do with a native table of six files and four columns. WinUI has none
in the box (its DataGrid is a separate package), so WPF's two stood in: a `ListView` with a `GridView`, whose keyboard
moves by row as `TableView`'s does, and a `DataGrid`, whose keyboard moves by cell. The Open dialog's file list was only
dumped: it never got the focus. `checks/tables-fluent.json` makes the same moves on the table of the Fluent sample.
NVDA's keys here are its table keys and its object keys; Narrator's its table keys (Ctrl+Alt+arrows) and scan mode.

**What UIA has for the native ones.** The `ListView` is a DataGrid with Grid, Table (by row) and Selection; it has a
Header of HeaderItems that offer Invoke, and DataItems whose cells are Text with GridItem and TableItem and cannot be
focused. The dialog's is a List of ListItems with Grid and Table, its cells are Edits named by their column with their
text as the value, and its header does not say how the list is sorted.

**What was heard of the ListView (2026-12-24, run `tables-native-1`):**

| Move | NVDA | Narrator |
|---|---|---|
| Tab to the table | "Files data grid", "alpha.txt data item" | "Enter table files, 6x4, alpha.txt, non-selected" |
| Down | "beta.md data item selected" | "beta.md, selected" |
| A cell to the right | "delta.png row 3 Name column 1", then "310 KB Size column 2" | "310 KB, column header size, row 3 of 6 column 2 of 4" |
| One more | not asked | "picture, column header kind, column 3 of 4" |
| A cell down | "7 KB row 4" | "text, row 4 of 6" |
| Down again, after the cells | the row below the keyboard's: "omega.zip data item selected" | the same: "gamma.txt, selected" |
| The column's header | not asked | "Size, column header" |
| The whole row | not asked | "gamma.txt, column header name, column 1 of 4, 7 KB, column header size, …" |
| Scan mode, T | not asked | "files, data grid, columns name size kind changed, contains six rows" |

**Of the DataGrid,** where the arrows move by cell, both readers say each cell as the focus comes to it, with its
column and then its row, and both say "custom" for the cell. NVDA says the first cell's text twice.

**What was heard of HultUI's** (runs `tables-fluent-1`, `tables-fluent-2`), eight files and four columns, whose keyboard moves by row too:

| Move | NVDA | Narrator |
|---|---|---|
| Tab to the table | "Downloads data grid" | "downloads, data grid, columns name type size date added, contains eight rows" |
| Down | "Quarterly report.pdf, Type PDF document, Size 2.4 MB, Date added … data item selected 1 of 8" | the same words, "selected, 1 of 8" |
| A cell to the right | nothing with its table keys; object keys: "Budget 2027.xlsx row 4 Name column 1", then "Excel workbook Type column 2" | "Windows installer, column header type, row 3 of 8 column 2 of 4" |
| One more | the same way | "87.8 megabytes, column header size, column 3 of 4" |
| A cell down | not asked | "86 KB, row 4 of 8" |
| Down again, after the cells | the row below the keyboard's: "Budget 2027.xlsx, …" | the same: "Budget 2027.xlsx, … selected, 4 of 8" |
| The column's header | not asked | "Type, column header" |
| The whole row | not asked | "Budget 2027.xlsx, column header name, column 1 of 4, Excel workbook, column header type, column 2 of 4, …" |
| The whole column | not asked | "column, PDF document, row 1 of 8, compressed folder, row 2 of 8, …" |
| Where am I | not asked | "row 4 of 8 and column 2 of 4" |
| Scan mode, T | not asked | "downloads, data grid, columns name type size date added, contains eight rows" |
| A header, Enter | "Size, sorted descending", "Sorted by Size, descending" | the same, with "header item" |
| Back to the row, sorted elsewhere | "Quarterly report.pdf, … selected 5 of 8" | "Enter table downloads, 8x4, quarterly report.pdf, … 5 of 8" |
| A cell of the sorted column | not asked | "367.1 MB, column header size, sorted descending, column 3 of 4" |

Whisper writes some file names as one word ("holidayphotos.zip"), which failed three steps of the second run. The check
now takes both spellings, and the same recordings pass by it.

**What it means.**

- **By cell the words are the native ones**, in the same order, from both readers.
- **By row HultUI says more:** the row's label has every column's text, where WPF says the first cell's only. That is
  `RowLabel`, as before this step.
- **NVDA's table keys (Ctrl+Alt+arrows) do nothing on HultUI's table.** NVDA gives them only to a row whose class is
  WPF's `ListViewItem`. Its object keys read the same cells. See `docs/DECISIONS.md`.
- **Narrator's keys with Shift opened the window's menu bar** in the first run: Narrator takes the arrow, and the
  sample saw Alt pressed and let go. `MenuBar` no longer counts Alt as pressed alone while Ctrl or Shift is down.

### 7.8 Text in another language (plan 25, step 3.4)

`checks/language-fluent.json` tabs to a field in French at the end of the Fluent sample's Form page. The sample says
that it is in English, and so is the field's label.

**What was heard (2026-12-24, run `language-3.4-1`):**

| Step | NVDA | Narrator |
|---|---|---|
| Tab to the field | "Your answer in French edit", "French (not supported)", "Bonne nuit, les petits." | "Enter French (France), your answer in French, edit", then the text |
| The current line | "Bonne nuit, les petits." | – |
| Shift+Tab, back to English | "Send button" | "Send, button" |

- **NVDA asks for a French voice for the text alone.** Its log has `LangChangeCommand ('fr_FR')` before the text, and
  `('en_US')` before the name and before "Send". It says "not supported" since the VM has English voices only, so
  the change of voice itself was not heard in either reader.
- **Narrator says the language** as it comes to the field, and nothing of it on the way back. The words are Whisper's
  transcript: "Enter French, France".

### 7.9 A terminal by keyboard (plan 25, step 3.5a)

`checks/terminal.json` works the terminal sample on its own demo shell (`--demo`), which has the focus from the start.
The sample is built only when asked for: `Publish-GuestApps.ps1 -Apps terminal`.

**What was heard (2026-12-24, run `terminal-3.5a-3`):**

| Step | NVDA | Narrator |
|---|---|---|
| The app starts | "Demo shell document demo:~$", then "Leave the terminal: Ctrl+Shift+L, Selection mode: Ctrl+Shift+M" | "demo shell, leave the terminal, control shift L, selection mode, control shift M" |
| Ctrl+Shift+M | "Selection mode: arrows move, Shift selects, Enter copies, Esc ends" | the same |
| Up, Home, Ctrl+Right | "126 columns × 36 rows", "1", "columns" | the same |
| Ctrl+Shift+Right | "columns selected" | "columns selected" |
| Escape | "columns unselected", "Selection mode off" | "demo dollar, selection mode off" |
| Ctrl+Shift+L | "Program combo box Demo shell collapsed" | "program, demo shell, combo box, read only, collapsed" |
| Shift+Tab back | "Demo shell document demo:~$", then the two keys | "demo shell", then the two keys |
| Tab to a link, in the mode | "a hyperlink (Ctrl+click) link" | "demo shell document, link, a hyperlink, control plus click" |
| Menu | "Open link collapsed 1 of 8" | "open link, menu item, collapsed, one of eight" |

**What it means.**

- **A document's keys have to be announced.** NVDA reads its description. Narrator reads neither HelpText nor
  FullDescription of one (both tried).
- **An announcement made as a reader first asks for the window is lost in NVDA**, whose focus is not in the app yet.
  A second later it is heard.
- **Narrator kept the first Tab or Shift+Tab after new output for itself**, and moved the focus from where its own cursor was.
  A shell missed its completion key. `main` before this step did the same (run `terminal-3.5a-main`). Fixed, below.

**Why Narrator took Tab, and the fix (2026-12-25).** The terminal's text said it was read-only (UIA's `IsReadOnly`
text attribute), and so did its value. New output takes the caret to another line, Narrator's cursor follows it there,
and the next Tab is Narrator's: the window gets no key message, and Narrator says "title bar", where it went. After a
letter typed on the same line it does not happen. It looks like the way Narrator works in a web page, where Tab goes
on from its own cursor; that is a guess from what it reads and does, for nothing Microsoft has written about it was
found. A traced build, which wrote down each call Narrator made and each key the window got, had one thing switched at
a time (runs `narrator-tab-1` to `-4`):

| Switched | The Tab after output reaches the program |
|---|---|
| **Nothing** | **no, 3 of 3** |
| No announcement of the output | no |
| No text-changed event | no |
| A text range that says it can be selected | no |
| Control type Text (also with Windows Terminal's class name) or Pane | no |
| No caret event, or no caret told as the selection | yes |
| Control type Edit | yes |
| No text pattern | yes |
| **The text says it is not read-only** | **yes, 4 of 4; two with Shift+Tab** |
| The same, only from the cursor's line on | yes, and Shift+Tab |
| The Value pattern says it is not read-only | yes, and Shift+Tab |

Most rows were heard once, the two in bold several times. Either answer, the text's or the value's, is enough for
Narrator to leave Tab alone. The terminal now says its text is not read-only, which is also true: the user types in
it. Windows Terminal says the same of every range. The others cost more: without the caret Narrator does not read
where the cursor goes, and an Edit is called one.

**What else is heard differently.** Narrator says "editing" after the terminal's name, as it does of Windows Terminal. It no
longer says "new line" after typed letters, nor the old prompt before the output. NVDA says the same as before.

**The Windows consoles do not lose it.** The same small shell (`guest/console-reference.ps1`, app `conhost` or `wt` in a check)
got the first Tab and Shift+Tab after output in both. Conhost's text is a Document, as the terminal's is, and Windows
Terminal's is a Text; neither has a Value pattern. So the control type was not what had to change.

**Two ways such a check proves nothing.** Both came in the first check of a Narrator run, and both were OneDrive's window
taking the foreground (§2.7). The harness now keeps it away, and would notice another.

- **The letters did not arrive either.** The terminal lost the foreground after it started, and the app got no key at all.
- **Narrator had left the text.** Once the unchanged build got its Tab: Narrator had said "pane" after the output, and said
  nothing of the output after that.

### 7.10 An icon in the notification area (plan 25, step 3.3)

`checks/tray.json` closes a window that hides, goes to its icon with the keyboard, reads the menu and brings the window
back. The app is `guest/tray-app` (`Publish-GuestApps.ps1 -Apps tray`). The native reference is the same in Windows Forms
with the system's own popup menu, `guest/tray-reference.ps1`.

**What was heard (2026-12-25, runs `tray-3.3-2` to `-4`).** The words are HultUI's; but for the name and the place among
the icons, the reference's are the same:

| Step | NVDA | Narrator |
|---|---|---|
| To the icon | "Tray sample, 3 changes button 1 of 3" | "system tray overflow window, pane, tray sample, three changes, button, one of three" |
| Shift+F10 | "unknown", "Context menu" | "window, context, menu" |
| Down | "Open window o" | "open window, menu item, one of five" |
| An item that cannot be used | "Nothing to send unavailable n" | "nothing to send, menu item, 2 of 5, disabled" |
| A checked item | "Sound & light checked s" | "sound and light, menu item, checked, three of five" |
| A submenu | "Pause subMenu p" | "pause, menu item, collapsed, four of five" |
| Right, Down | "One hour o", "All day a" | "1 hour, menu item, 1 of 2", "all day, menu item, 2 of 2" |
| Escape | "unknown" | "window" |
| Win+T, to the task bar button | "Tray sample - 1 running window button Operation 39.999084 percent complete" | "tray sample, one running window, button, operation 39.99984% complete" |

**The window comes back** by Enter on the icon, by the menu's first item and by Narrator's own press (Narrator+Enter).
The readers say the window and the element that has the focus: "Tray sample window, Fetch now button" (Narrator the
element only before §7.12).

**What it means.**

- **The tooltip is the icon's name**, and the menu needs nothing from us: Windows draws it and tells the readers.
- **"Unknown" is NVDA's word for the native menu too**, as it opens and after Escape. So it is not ours to change.
- **The progress is read on the task bar button**, which the docs had denied. Neither reader said anything as it went
  from 40 to 60 and 80 percent while the window had the focus. The odd 39.999 is what Windows makes of 4,000 of
  10,000. The reference has no progress to compare with.
- **A HultUI window with nothing focused comes to the front in silence**, in both readers. It is not the tray's doing: the
  other apps do the same as they start (runs `headings-fluent-3`, `step35b-1`). Fixed since: §7.12.

**Four traps for such a check.**

- **The first Win+B on a fresh desktop goes to the Start button**, so a check that proves nothing comes first.
- **A new icon is among the hidden ones**, the newest program's first. Narrator has one of its own, which comes before
  the reference's.
- **The flyout stays open behind a window that came back**, and Enter on its button then closes it. Each trip starts
  with Esc and Win+B, twice; after the menu even that is not enough, so Narrator's press is a check of its own.
- **Narrator takes longer than six seconds over the task bar button**, and the next key cuts it off. That is why the last
  run failed on the word "complete", which the check no longer asks for; its recording has the rest.

### 7.11 One of each control (plan 25, step 3.6)

`checks/controls-walk.json` goes through `scripts/orca/Walk`, the app Orca is heard with (10): `Publish-GuestApps.ps1
-Apps walk`. It listens for the new value after a key, not for the key.

**What was heard (2026-12-25, run `step36c`):**

| Step | NVDA | Narrator |
|---|---|---|
| Tab to a read-only field | "Fixed edit read only abc" | "fixed, edit, read-only, abc" |
| Dropdown opened, Down, Enter | "Medium 2 of 3", "Large 3 of 3", "Size combo box Large collapsed" | "medium, 2 of 3, selected", "large, 3 of 3, selected", "size, large, combo box, read only, collapsed" |
| Number field, Up | "Copies spin button 5", "6" | "copies, spinner, 5, minimum zero and maximum 100", "6" |
| Slider, Right | "Volume slider 30", "31" | "volume, slider, 30%", "31%" |
| Time field, Up | "At spin button 09:30 AM", "10:30 AM" | "At, spinner, 9.30 a.m., editable", "10.30 a.m." |
| Check box, switch, each with Space | "checked" | "checked" |
| Radio button, Space | "Hourly radio button not checked 1 of 2", "checked" | "Hourly, radio button, non-selected, one of two", "selected" |
| Date field opened | "Tuesday, December 22, 2026 22 of 33" | "Tuesday, December 22, 2026, 22 of 33, selected" |
| Right, Down, PageDown, Up | "Wednesday, December 23, 2026 not selected 23 of 33", then December 30, January 30 and January 23 | the same days, with no "not selected" |
| Enter | "From combo box 1/23/2027 collapsed" | "From, January 23, 2027, combo box, read-only, collapsed" |

**What it means.**

- **NVDA hears a radio button's choice from the event `ElementSelected` alone.** With only the change of the property
  `IsSelected` it said nothing after Space. The bridge raises both, as WPF and WinUI do.
- **Narrator reads an Edit's changes from its text pattern.** A time field has no text to walk through, and Up was silent.
  Five forms of it were heard in one run (`step36-forms`):

| Form | Narrator, after Up |
|---|---|
| Edit with the Value pattern, as it was | nothing |
| The same, and the change told with its old value | nothing |
| **Spinner with the Value pattern** | **"10.30 a.m."** |
| The same, and a text-changed event | "10.30 a.m." |
| Combo box with the Value pattern | "Charlie, 10.30 a.m., combo box": the name each time |

- **NVDA reads all five alike**, with the word for the type: "edit", "spin button", "combo box".
- **A date field that can be typed in** (`AllowTyping`) is a combo box, and both readers say its new date.
- **What Whisper writes** may be "December 30th", "9.30am", or "thrum" for "From". The matcher takes the first two (5.3), and
  the check the date beside the third. The run marked two Narrator steps failed for such spellings; the same transcript
  passes all 24 with the rule in place.

### 7.12 A window with nothing focused

`checks/nofocus.json`: what a reader says when a window comes to the front and nothing in it has the focus. It runs on
three native windows titled "Weather report" (`guest/nofocus-reference.ps1`: Windows Forms, WPF, plain Win32) and on the
Fluent sample, whose window opens with nothing focused. The tray app (§7.10) was heard with
the same steps, from its icon too.

**What was heard (2026-12-25; runs `nofocus-native-1` and `nofocus-fixed-2`).** Every announcement came once.

| The window | NVDA | Narrator |
|---|---|---|
| Windows Forms, plain Win32 | "Weather report" | "Weather report window" |
| WPF | "Weather report window" | "Weather report window" |
| HultUI before | nothing | nothing |
| HultUI now | "Fluent Sample window", "Tray sample window" | the same |

Each window said this at launch, back from the Start menu, by Alt+Tab, and when it had been hidden and came back. In the
Alt+Tab step NVDA often says the switcher's entry first ("Tray sample row 1 column 1 1 of 1"); that was all it said of a
HultUI window before.

**The focused element in each native window is the window itself**, with HasKeyboardFocus and IsKeyboardFocusable true.
HultUI's answered the same, and still nothing was said: a reader speaks on the focus event, and the bridge sent one only
when an element had the focus. It now sends it on the window's root as the window comes to the front.

**A launch needed more.** With that event in place, everything but the launch was heard. A traced build (run
`nofocus-probe-1`) shows why, in milliseconds after the reader first asked for the window:

| Time | What happens |
|---|---|
| 0 | The window is shown, and the reader asks for its root |
| 24 to 45 | The window is told it came to the front |
| 25 to 126 | The focus event goes out on the root; Windows returns success; **neither reader says anything** |
| 42 to 162 | The reader's last ask |
| 124 and later | The same event, sent again on purpose: both readers say the title, once |

So a new window's own announcement waits until the reader has asked for nothing for 200 ms, at most a second after its
first ask. The one sent at 126 ms and lost was in a launch whose asks went on to 162 ms, so a fixed 100 ms would not do.
An element that has the focus as the window opens is told at once, as before, and was heard (the terminal sample).

**With an element focused** (runs `nofocus-fixed-2`, `nofocus-wpf-tab-1` and, for the fixed Narrator row, `title-fixed-1`):

| Step | Reader | WPF | HultUI |
|---|---|---|---|
| The first Tab, after the title was said | NVDA | "Refresh button" | "Fetch now button" |
| | Narrator | "Weather report window, refresh, button" | "tray sample window, fetch now, button" |
| Back from the Start menu | NVDA | "Weather report window", "Refresh button" | "Tray sample window", "Fetch now button" |
| | Narrator | "Weather report window, refresh, button" | "fetch now, button" before 2026-12-25; now the title too: "Fluent sample window, back, button" |

Narrator says the title again with the first element in both, so that is not a repeat of ours. A Tab inside the window
says the element only. The tray sample back from its icon is "tray sample window, fetch now, button".

**Narrator left HultUI's title out because the window's root gave no name.** The root left its name to Windows' own
provider for the window, so a client that asks UI Automation for it gets the title, and so did our dumps. Narrator asks
the root itself too, 5 to 15 ms after the focus event, as it reads the focused element's ancestors. It got no answer and
said nothing of the window. WPF's root answers its title, and HultUI's does now (`UiaFragmentRoot.GetPropertyValue`).

A traced build with one change at a time shows that nothing else matters (runs `title-probe-1` to `-3`, Narrator, back
from the Start menu with a button focused):

| Changed | Narrator says the title |
|---|---|
| The focus event as Windows gives the window the keyboard, 400 ms late, or on the root first | no |
| The root's HasKeyboardFocus false while an element has the focus, as WPF's is | no |
| No unnamed pane between the element and the window, or a runtime id of the root's own | no |
| WPF's ClassName and FrameworkId, on the root or on the element; the root's other strings and states | no |
| The root's Name | **yes** |

The system events and the focus event come in the same order and within 10 ms in both windows, so they were no lead.
A window that opens with an element focused gets its title in Narrator too ("HultUI - Terminal window, demo shell,
editing"). A HultUI surface in a Windows Forms control still leaves its name to Windows: it is not a window of its own.

A title that changes while the window is in front is not said, before the fix or after it (NVDA, Junction switching
repository, runs `title-base-1` and `title-fixed-1`). Back in the window NVDA says the new title. Narrator was not
heard at such a change: Junction kept the repository NVDA's check had opened, so nothing switched.

**A start by hand** (Win+R, the path, Enter; three in each reader) says it too. In one of Narrator's three the
transcript has "traysample window" as one word, and the report calls that a failure.

### 7.13 HultUI in a Godot game (plan 26, phase 3)

`checks/godot.json` has the page of 7.11 in a Godot game (`scripts/orca/GodotWalk`), the sample game, and Godot's own controls to
compare with. `Publish-GuestApps.ps1 -Apps coinfield,walk-godot -Godot <path>` exports both games; Godot needs its export
templates for that.

**What was heard (2026-12-26, runs `godot-p3-d` to `-f`):**

| Step | NVDA | Narrator |
|---|---|---|
| Required field; a digit; Tab; back | "Code edit required blank", "Code: Enter five digits.", "Code edit required Enter five digits. 7" | "Code, edit, required", "code, enter five digits", "Code, edit, 7, enter 5 digits, required" |
| Text area: Ctrl+Home, Right, Down | "one", "n", "two" | "one", "n", "two" |
| Dropdown, opened, Down, Enter | "Size button Medium collapsed", "Medium 2 of 3", "Large 3 of 3", "Size button Large collapsed" | "Size, combo box, medium, collapsed, has pop-up", "Medium, 2 of 3, selected", "Large, 3 of 3, selected", "Size, combo box, large, collapsed" |
| Number field, slider: a step up | "Copies spin button 5", "6"; "Volume slider 30", "31" | "copies, spin button, 5, minimum zero and maximum 100", "6"; "volume, slider, 30%", "31%" |
| Time field, Up | "At spin button 09:30 AM", "10:30 AM" | "At, spin button, 9:30 a.m., editable", "10.30 a.m." |
| Switch, radio button, expander | "pressed"; "Hourly radio button not checked 1 of 2", "checked"; "Details button collapsed", "expanded" | "wireless, button, on"; "radio button, non-selected, one of two", "selected"; "Details, button, expanded" |
| Date field opened, Right, PageDown | "Tuesday, December 22, 2026 22 of 33", "Wednesday, December 23, 2026 not selected 23 of 33", "Saturday, January 30, 2027" | the same days, with their place |
| A button that announces, twice | "1 files copied", "2 files copied" | the same |
| Tabs, Right | "First tab selected 1 of 2", "Second tab selected 2 of 2" | "First tab item, one of two, selected", "second tab item, 2 of 2, selected" |
| A list of 3,000, Down, End | "Lines list", "Line 1 1 of 3000", "Line 2 2 of 3000", "Line 3000 3000 of 3000" | the same, with "selected" |
| The game asks before it ends | "Quit the game? dialog This round is lost.", "Stay button" | "quit the game, dialog, stay, button, this round is lost" |

**What it means.**

- **NVDA needs to leave the window once,** or it may say the title and nothing else. When Godot starts slowly NVDA takes the window for
  one with no support of its own (godotengine/godot#125827), and Godot's own controls are silent too (run `godot-p3-b`). Every start is slow
  in the VM. So each check opens the Start menu and closes it first, for NVDA only, with `alsoInFront`. Narrator needs nothing.
- **`-DebugNvda`** has NVDA write what it does with each UI Automation event, and why it drops one. That is how the cause was found.
- **A time field was silent as Up changed it** (run `godot-p3-d`), in both readers, for the reason in 7.11. It is a spin button here too now.
- **Narrator missed one word once:** "Unable to move narrator cursor" after a letter and Ctrl+Left (run `godot-p3-f`). It did not come
  back in ten tries in HultUI's field and ten in Godot's own (run `godot-words-a`), so the cause is not known.
- **Less than in 7.11:** NVDA says "button" for a dropdown, and neither reader says "invalid": Godot has no such role or state.

### 7.14 How rich text looks, and a pasted picture (plan 16, stages 5 and 9)

`checks/formatting.json` asks for the formatting at the caret (NVDA+F, Narrator+F) on each kind of word on the Fluent sample's Rich
text page, reads the same line with the readers set to tell formatting as they read, and pastes a screenshot of the window
(Alt+PrintScreen, which puts a bitmap on the clipboard and no PNG). The WinUI reference's `RichEditBox` is asked the same.
`Publish-GuestApps.ps1 -Apps fluent,winui` builds both.

**What was heard (2026-12-28, run `pr213-formatting-1`).** Asked for the formatting, in HultUI:

| At | NVDA | Narrator |
|---|---|---|
| A level 1 heading | "style Heading 1 Segoe UI Variable Text 18.4 pt white on very dark grey align left" | "Font information, Segoe UI Variable Text, semi bold, size 18.4, background color black, foreground color white" |
| Plain text | "style Paragraph Segoe UI Variable Text 10.5 pt white on very dark grey align left" | the same with "normal, size 10.5" |
| Bold; italic | the same with "bold"; "italic" | "bold"; "italic" |
| Underlined; struck | "underlined"; "strikethrough" | "single underline"; "single strike through" |
| Code | "monospace 9.7 pt" | "monospace, normal, size 9.7, background color dark slate gray" |
| A link | "light pale aqua-blue on very dark grey underlined" | "single underline, … foreground color light sky blue" |

WinUI's is said in the same words, with no style: it gives no StyleName. Narrator gives its size only for a word that was formatted.

Reading by line, and pasting:

| Step | NVDA | Narrator |
|---|---|---|
| Down to the line with each kind | "Text can be bold bold no bold , italic italic no italic , underlined underlined not underlined , strikethrough struck no strikethrough , monospace 9.7 pt code …" | "Paragraph, size 10.5, end bold, text can be, bold bold end bold, italic italic end italic, underline underlined end underline, strikethrough struck no strikethrough, contains font, size, background color, code …" |
| Ctrl+V | "Adding picture…" | "adding picture", and "picture" when it is there |
| Up | "Picture" | "picture" |
| Ctrl+Z, then Down from the heading | "Text can be bold, …": it is gone | the same |

**What it means.**

- **The runs are right:** both readers say each start and each end once, at the right word, and the tree's runs (`dumpTree` now
  prints them) are the same in both.
- **NVDA is told by its settings:** it says formatting as it reads only when that is turned on. A check's `nvdaIni` adds lines to
  NVDA's settings for that check alone. Narrator's is its verbosity level, Narrator+V, which stays for the checks after it: a check
  that changes it puts it back.
- **The screenshots found what no reader would say:** pasted at a heading's end, the picture left an empty heading after it, so what
  was typed next was one too. It is body text now, as after Enter there.

### 7.15 Text to select in a label (`TextElement.Selectable`)

`checks/labels.json` goes to the Fluent sample's About page, whose texts can be selected, reads one by line, selects in it and tabs on;
does the same in a WinUI `TextBlock` with `IsTextSelectionEnabled` (guest/winui-reference `--text`); and selects in Junction's
commit message, a `TextSelectionGroup` with a label a line. `Publish-GuestApps.ps1 -Apps fluent,winui,junction` builds them.

**What was heard (2026-12-31, run `labels-1a8c`)** in the Fluent sample, a text of two lines:

| Step | NVDA | Narrator |
|---|---|---|
| Tab to the text | all of it, once | the same |
| This line, next line (numpad 8 and 9, Narrator+I and O) | the first line alone, then the second alone | the same |
| Shift+Right, three times | "A selected", "space selected", "H selected" | "comma selected", "space selected", "T selected" |
| Shift+Left | "H unselected" | "T unselected" |
| Shift+End | the rest of the text, then "selected" | the same |
| Shift+Home | the text, then "unselected" | what is no longer selected, "unselected", then what is, "selected" |
| Ctrl+A | the text, then "selected" | the same |
| Tab | the next text, once | the same |

In Junction the commit's title says "E selected", then "xtend the top file selected", and Tab goes on to the next button, in both readers.

**What it means.**

- **Narrator selects from where it was reading.** Its reading commands move the label's caret, so Shift+Right after them starts at the comma it
  read last. NVDA's review keys move nothing in the app.
- **Narrator does not keep Tab here** (7.9): it moved on after each selection.
- **A line of a group tells its own part only.** Ctrl+A with the title already selected, and Shift+Down onto the empty line under it, are
  silent in both readers: nothing changed in the title, which has the focus (TODO.md).
- **Narrator reads a text twice when all of it is selected already as the focus comes to it:** its name, then what is selected, "it has two
  lines from now on, it has two lines from now on, selected". Seen on the message's last line after Ctrl+A. NVDA says it once, without "selected".
- **WinUI is no measure here.** Its `TextBlock` is no Tab stop, so the first run never reached it. Clicked into (run
  `labels-1a8c-winui-click`), Shift with the arrows, Home and End selected nothing, and Ctrl+A selected all of it with nothing said. The check
  clicks now.

### 7.16 Misspelled words (docs/design/SPELL-CHECK.md, stage 4)

`checks/spelling.json` goes to the walk app's Subject (a text input), Message (a text area) and Description (a rich text), which are checked against
English by the VM's own Windows, and types a misspelled word in a WinUI `TextBox`, which checks spelling too.
`Publish-GuestApps.ps1 -Apps walk,winui` builds both.

**What was heard (2026-12-31, runs `spelling-8877` and `spelling-8877-again`)**. A step done in more than one field was the same in each:

| Step | NVDA | Narrator |
|---|---|---|
| Ctrl+Right onto the word | "spelling error teh out of spelling error" | "misspelled, teh" |
| Right, letter by letter, onto it | "spelling error, t" | "misspelled, t" |
| Down to its line | "A spelling error wrod here." | "A misspelled wrod here." |
| Tab to the field | "Subject edit Fix spelling error teh typo" | the text, with nothing of the error |
| "teh" typed, then a space | the keys, and its own sound (see below) | the keys, then "misspelled, teh" |
| Shift+F10 on it | "the 1 of 12" | "The, menu item, one of twelve" |
| Enter | "Subject edit Fix the typo" | the same |
| In a heading | "heading level 2 spelling error Teh title" | "misspelled, Teh", by word |

In WinUI NVDA says the same words. Narrator says "misspelled" there as the word is typed, and nothing as the caret comes back to it.

**What it means.**

- **The words are right:** in the tree dumps the annotation is on the misspelled words alone, and every other run has an empty list. The step
  screenshots have a red line under the same words, and nothing drawn twice or cut off.
- **NVDA's sound was not heard, as its runs are not recorded.** Its log shows that it read the typed word's last letter 80 ms after the space, with
  `invalid-spelling`, and its source plays `textError.wav` on exactly that.
- **WinUI corrects common slips by itself:** "wrod" became "word". The check types "gropf", for which it has no correction.
- **NVDA's log has "Error fetching formatting for last character of previous word" at each Tab out of a field.** Tab counts as the end of a word, and by the time
  NVDA looks, it has let go of the field it left. It is NVDA's own, and nothing is lost by it.
- **Whisper writes Narrator's "teh" as "tay" and "wrod" as "rod",** and once "A misspelled" as "Aim is spelled". The check allows for that.

### 7.17 A text area for code (docs/ELEMENTS.md §16, "Editing code")

`checks/code-editing.json` goes to the Script field on the Fluent sample's Controls gallery page (`Publish-GuestApps.ps1 -Apps fluent`). Tab
indents there, so what matters is that a reader says how to leave, and that both ways out work.

**What was heard (2027-01-02, runs `code-editing-a932-1` and `-2`)**:

| Step | NVDA | Narrator |
|---|---|---|
| Tab to the field | "Script edit Tab indents. Ctrl+M, then Tab, leaves the field", and the caret's line | "script, edit", the text, and then "tab indents. control + m, then tab, leaves the field" |
| Tab, Shift+Tab | nothing | "space" |
| Escape, Tab | the next control | the same |
| Ctrl+M, and once more | "Tab moves the focus", "Tab indents" | the same |
| The last item of the menu | "Tab moves the focus, Ctrl+M not checked 7 of 7" | "tab moves the focus, ctrl + m, menu item, unchecked, 7 of 7" |
| Down, to a line too long for the area | all of the line | all of it |
| Two lines selected, Tab | "[1, 5], selected" | the two lines, "selected" |

**What it means.**

- **Narrator says how to leave only after the text**, here 23 seconds after the field's name. That is its order for a native field too (the value, then
  the HelpText, 7.4). It stops after some 185 characters of a text, so a long one should not make it later; that was not tried. The two
  steps that wait for it have `maxWaitMs`.
- **No line number is read**, by either.
- **The step screenshots** have the indent, the numbers, the long line scrolled sideways with the caret after its last character, and both
  selected lines indented and put back by one Ctrl+Z.

**The WinForms host** is not in this check: it draws with the graphics card's OpenGL, and the VM has none. `HostedTabKeyTests` asks its Tab on a real
machine, with a form that is never shown.

## 8. Where the VM may differ from real hardware

- **NVDA's modifier key.** The virtual keyboard sends Insert as a hardware key, which NVDA takes as its
  key. Caps Lock as the NVDA key is not tested. A laptop layout is not tested.
- **Typing echo.** Keys arrive as hardware scan codes at a steady pace; a person types unevenly, and
  NVDA's and Narrator's echo of typed characters and words depends on timing. A check that types waits
  between keys; fast-typing behaviour is not covered.
- **Timing.** The guest has 4 processors, no GPU (the software renderer) and a virtual disk. Speech may
  start later than on the desk PC, and a reader may drop or merge events differently when the app is
  slower. A check asserts words and order, not delays; "too slow" is a judgment item.
- **Audio.** The readers speak into a virtual cable, not a sound card. Narrator's speech is heard
  through Whisper's transcript, which can mishear short words or names (§5.3 lists the allowances). The
  judgment videos carry the cable's audio, which is the same audio a speaker would play.
- **Screen.** One 1920 × 1080 screen at 100 %, not the desk's 4K at 150 % and 1440p at 100 %. Checks
  that depend on DPI are not covered.
- **Mouse.** Clicks are hardware-like but exact and instant; hover timing is not covered.
- **Versions.** NVDA 2026.3.2 and the evaluation's Narrator (build 26300, the same build as the desk
  PC). A change in either is a new baseline.

## 9. Cost and what it could not check

**Before the VM (2026-12-18):**

- **Downloads:** six files, 8.30 GB, about 60 minutes in all. The ISO took 18 minutes at 7–9 MB/s;
  ffmpeg took 30 minutes, because gyan.dev sent it at about 74 KB/s. NVDA's SHA-1 matches NV Access's
  update service and its signature is NV Access's; the Whisper model's SHA-256 matches Hugging Face's.
  ffmpeg and whisper.cpp are unsigned, which is normal for those builds.
- **Disk so far:** 11.2 GB in `D:\HultUI-ReaderVM` (downloads 8.30, host tools 0.34, one published
  build with its worktree 2.60).
- **The user's time:** two approvals, two elevated lines, one reboot.
- **Proven without the VM:** the assertion rules (`Assert-Speech.ps1 -SelfTest`, 23 of 23 then) and the
  transcript path (`Test-Transcription.ps1`, 10 of 10: a Windows voice reads the round 22 phrases into
  WAV files, Whisper transcribes them, each passes or fails as it should).

**The VM (2026-12-18, after the reboot):**

- **Building it:** `New-ReaderVm.ps1` 5.5 minutes from an empty folder to a signed-in desktop (the
  answer file, no person); `Install-GuestTools.ps1` 2.6 minutes (NVDA, the cable, ffmpeg, Git, the
  agent, a restart, the checkpoint). Publishing one build of the apps: about 2 minutes.
- **Fitting it to the readers:** about 2.5 hours of runs and fixes on the build before the fixes: the
  recorder (§2.6), Narrator's quiet wait, Narrator's first-run dialog, the Fluent console window, the
  Windows folder picker in front of Meridian's prompt, and Junction's key paths (§7).
- **A run:** the whole round 22 list in both readers takes about 37 minutes, about 30 of them with the
  VM running and the timing lock held (in holds under 45 minutes), then 1–2 minutes of Whisper on the
  host. The known-good file in both readers: about 8 minutes.
- **Disk:** 46.5 GB in `D:\HultUI-ReaderVM`: the VM 26.4 (its disk 22.6, the checkpoint's saved state
  3.8), downloads 8.3, published builds 10.4 (four builds, each a 0.7 GB pack and its detached worktree
  with build output; old ones can be deleted), runs 0.6 (about 300 MB for a whole round in both
  readers), tools 0.3, the guest payload 0.5.
- **The evaluation:** not activated (no network), so Windows shows "Windows License is expired" on the
  desktop and shuts down an hour after boot; runs restore the checkpoint past 45 minutes of guest time
  (§2.1). The watermark is in the judgment videos' bottom right corner.

**What the harness could not check:**

- **Real hardware:** NVDA with Caps Lock as its key, a laptop keyboard layout, DPI scaling other than
  100 %, hover, uneven typing speed, and real timing (the guest has no GPU). §8.
- **Vesper's viewer and diff** (step 11 (e) changed their Tab too): Vesper is not among the VM's apps.
- **Finding 5 (a11y-row-level):** checked, and fails as expected: Files rows are flat siblings in the
  tree, so every row says "level 1". It passes only once that finding is fixed.
- **Judgment items:** whether a phrase is natural, wordy, too slow or cut off. These went to the user
  as captioned clips (§6).
- **Narrator's exact words:** they come from Whisper's transcript, which can mishear (§5.3). A failure
  in Narrator alone is checked against the clip before it is reported.

## 10. Orca, on Linux (plan 25, step 3.6)

The VM has Windows readers only. **`scripts/orca/orca.sh`** does the same for Orca, in WSL's Fedora on this PC. The
script's first lines say how to use it.

- **What is captured:** Orca's own debug log has a line for each phrase it hands the synthesizer. The script prints
  what was said after each key. It asserts nothing; someone reads it.
- **How it runs:** Xvfb, a D-Bus session, the accessibility bus, the app and Orca, all in a mount namespace that goes
  when the run ends. No window, no sound, and nothing installed: Orca's 14 packages lie unpacked in `~/orca-try`.
- **Time:** `setup` once, `build` about a minute, `hear` about a second a key. Three runs side by side disturb
  nothing.
- **The app** is `scripts/orca/Walk`, with one of each control, the Fluent sample, or any program by its full path: so the
  exported Godot game `scripts/orca/GodotWalk`, which shows the same page (plan 26, 4.6).

**What was heard (2026-12-25, Orca 50.3):**

| Step | Orca |
|---|---|
| The app starts | "Controls", the window's title |
| A required field; 12 typed in it; Tab | "Code, entry required", "1", "2", and at the next field "Code: Enter five digits." |
| Number field, Up | "Copies, spin button, 5", "6" |
| Slider, Right | "Volume, slider, 30", "31" |
| Dropdown opened, Down, Escape | "List with 3 items, Medium", "Large", "Size, combo box, Medium" |
| Date field opened, Right, PageDown | "Tuesday, December 22, 2026", "Wednesday, December 23, 2026, not selected", "Saturday, January 23, 2027, not selected" |
| Time field, Up | "At, entry, 09:30 AM", "10:30 AM" |
| Check box, switch, radio button, expander, each with Space | "checked", "pressed", "selected", "expanded" |
| Tabs, Right | "First, page tab", "Second, page tab" |
| Text area, Up, Down | "one", "two" |
| A button that announces | "1 files copied" |
| A table (Fluent sample), Down | "Downloads, table with 8 rows 4 columns", then the row with each column's title |
| A list of 3,000 rows (served on demand), Down, End | "Lines, List with 3000 items, Line 3", "Line 3000" |
| Alt+V in the Fluent sample, Down, Escape | "menu, Dark mode, checked", "Animations, checked", "View, collapsed" |
| A link, a field with an error on arrival | "terms of use, link", "check box not checked required, invalid entry, Accept the terms." |
| A text that can be selected in (Fluent sample's About page, 2026-12-31, Orca 46.1), Shift+Right, Shift+End, Ctrl+A, Tab | the text and "label", "A, selected", the rest and "selected", "entire document selected", "Text unselected." and the next text |

**What it means.**

- **Orca needs an active window among the application's children.** It looks for one at every key, and with none it forgets
  what has the focus. Before the bridge had a window, no change in a control was said.
- **Orca reads by role.** It says "required" and "invalid entry" of an `entry` only, takes a radio button's `checked` and not its
  `selected`, and a combo box's choice from the attribute `valuetext`.
- **A window that comes to the front with nothing focused in it** makes Orca search all of its objects for the focus: 3.4 s
  with a list of 3,000 rows. An app that focuses something at the start does not have that wait.
- **It says some things twice:** a dropdown that closes is read as the focus comes back, and again as it collapses.
- **Not covered:** GNOME's and KDE's own desktops, Wayland, braille, and how it sounds.

### 10.1 HultUI in a Godot game (plan 26, phase 3)

`scripts/orca/GodotWalk`, exported for Linux (`--export-release Linux`), copied into WSL and heard by its path. It draws in memory
(Mesa) and needs nothing installed. Orca wakes Godot's support on its own.

| Step | Orca (2026-12-26) |
|---|---|
| Fields | "Code, entry required", "Code: Enter five digits.", "Fixed, read only entry, abc", "Notes, entry, two" |
| Dropdown opened, Down, Enter | "Size: Medium, button", "List with 3 items, Medium", "Large", "Size: Large, button" |
| Field with a list, opened | "City, entry, Oslo. Collapsed.", "Oslo", "Expanded" |
| Number field, slider | "Copies, spin button, 5", "6"; "Volume, slider, 30", "31" |
| Date field opened, Right | "From: 12/22/2026, button", "Tuesday, December 22, 2026", "Wednesday, December 23, 2026, not selected" |
| Time field, Up twice | "At, entry, 09:30 AM", "10:30 AM", "11:30 AM" |
| Check box, switch, radio button, expander | "checked", "pressed", "selected", "Expanded", "Collapsed" |
| A list of 3,000 rows, Down, End | "Lines, List with 3000 items, Line 1", "Line 2", "Line 3000" |
| The sample game | "Go on, button", "Size of the menus: Normal, button", "Draw on the graphics card, toggle button pressed" |

- **What Orca gets of a Godot game is less than of a HultUI app.** The list of what is missing, and what the bridge does about each, is
  in plan 26, 4.6.
- **Still silent:** a field with a list says nothing as the list closes with Escape. Orca follows the list's selection, and the focus never
  left the field.
- **After a new time Orca says the new letters too:** "10:30 AM", "10".
