# Changelog

All notable changes to DualSense Studio. Documentation is available in [English](README.md) and [Persian (فارسی)](README.fa.md).

## 2.4.3 — 2026-12-31

The source was read through again for this version. Tested with simulated games and controllers, not yet with a real one. [Reports from real games](https://github.com/basiliemami1-art/dualsense-studio/issues/new/choose) are welcome.

- **Native mode: far fewer short gaps in a game's own haptics.** When a game sent many trigger commands, each one that waited for Bluetooth held up the game's haptics a little, and that time was never made up, so the packets waiting for the controller slowly ran out. The lost time is now caught up. Found in the log of a real game. A single longer drop of the Bluetooth link can still be felt.
- Native mode: when Windows, HidHide or usbip-win2 fails to answer, the app says so and tries again. Before, an error at that moment could close the whole app, or leave native mode waiting without end.
- Native mode: muting the microphone at the very moment a game opens it can no longer leave it in the wrong state.
- A window that filled the screen fills it again when it comes back from the tray.
- Right after the first installation, changing the theme no longer jumps to the Status page.

## 2.4.2 — 2026-12-31

Played with a real DualSense Edge over Bluetooth: a game that only sends plain rumble, before the last small change, and a game with haptics of its own. Everything else was tested with simulated controllers. [Reports from real games](https://github.com/basiliemami1-art/dualsense-studio/issues/new/choose) are welcome.

- **Native mode: plain rumble follows your settings.** A game that uses the DualSense but only sends plain rumble was played with a fixed, plainer grain, and the haptic grain, the frequencies and the strength of low and high rumble on the Haptics page did nothing. They now apply, and can be changed while native mode is on. On twenty minutes recorded from a real game, "more detail" with both motors at 150% makes the usual rumble about three and a half times as strong, without reaching the limit. The one or two of 255 that some games leave on after an effect stay silent. Haptics that a game made for the DualSense are still passed on unchanged.

## 2.4.1 — 2026-12-25

2.4.0 was tagged but never released; everything is in this version. Tested with simulated controllers, games and sounds. [Reports from real games](https://github.com/basiliemami1-art/dualsense-studio/issues/new/choose) are welcome.

- **Smart haptics takes music for a shot far less often.** On made-up sounds, 1,116 mistakes in and around music became 291, and 2 of 279 single shots in music more are missed. An explosion that needs a second look comes about 60 ms later. It has not been measured with recordings of real games. [Numbers](https://github.com/basiliemami1-art/dualsense-studio/blob/main/docs/SMART-HAPTICS.md#what-was-measured).
- Forza's Data Out: gears, engine and road stay silent in menus, on pause and while the game loads. Before, a car that stood in the menu went on running in your hands.
- The switches for one game stay in reach after Alt+Tab: the page keeps showing the game that is open behind the window.
- A controller that drops out and comes straight back has the game again at once. Before, a second drop within five seconds left the game without a controller for up to five.
- Turning native mode off, pausing effects or closing the app takes back the trigger effects and motors a game left on. Turning the bridge off no longer waits for a start that is still under way.
- **Small windows.** From 790 × 520 on, every page fits: the tools move into the title bar, the profile into the line at the bottom, and texts wrap instead of being cut off.
- **Simple view**, next to the full one: it hides the advanced pages and sections, changes no setting, and names every hidden feature that is on. A short guide in five steps can be opened again at any time.
- Every control has a name for screen readers, all pages can be used with the keyboard alone, and all texts have a contrast of at least 4.5 to 1 in all themes, large ones 3 to 1.
- 3D view: a choice of quality (automatic, low power, high) and of 30 or 60 pictures a second. The automatic one gives up pixels before smoothness when the graphics chip cannot keep up, and takes them back slowly. On the Intel graphics of the test PC that is 60 pictures a second in front instead of 41, with fewer pixels, and about 16 MiB less memory. [Numbers](https://github.com/basiliemami1-art/dualsense-studio/blob/main/docs/PERFORMANCE.md).
- Pages that are longer than the window fade out at the edge where there is more to see.
- The game list follows at once when you switch to or from the light theme. Before, its rows kept their old colours and could not be read until the next start.
- Persian: percent signs, battery and levels stand on the same side of the number everywhere, and a status line without a reason no longer ends in a colon.
- Language: once you choose another one, a button next to it closes the app and opens it again in that language.
- A new icon. After installing or updating, the app asks Windows to redraw its shortcuts, which otherwise keep the old one for a while.

## 2.3.0 — 2026-12-24

- **Smart haptics**, for games without DualSense support, with a switch of its own on a new page and in the title bar. It is off until you turn it on.
  - It reacts to what you do. Your fire button, the game's own vibration and the sound of the game in front together tell when a shot of yours goes off, and each one is felt as a single clean push: short for a pistol, deep and long for a shotgun. The game's own vibration steps back for that moment, so no shot knocks twice. Shots of others while you fire, and hits you take, are told apart from your own.
  - Trigger feel: a gun trigger with free travel, then a short stiff stretch that breaks as the shot goes off. It fits itself to your weapon (light, heavy or automatic), and the aiming trigger gets as heavy as the weapon. Or a bowstring that gets harder the further you pull and snaps when you let go, or pedals.
  - Explosions, heartbeats, rain, wind, road, engine and gear changes can be felt too. Everything but shots and explosions is off in the shooter profile. Every effect has its own strength and a **Try** button.
  - Four ready profiles (shooter, driving, bow and adventure, gentle). Your own can be saved as a small `.dshaptic` file and sent to others; it holds only a name and numbers.
  - Two optional helpers, both off by default: a heartbeat while the edge of the game's picture stays red, and the official Data Out of Forza games for gears, engine speed, road surface and crashes.
  - Any program can be ruled out with **Not for this program**. In native mode it stands aside, because the game makes its own haptics.
  - It works from sound, so it guesses: in busy scenes it misses some shots, and it can take a beat in the music for one. [How it works and what was measured](https://github.com/basiliemami1-art/dualsense-studio/blob/main/docs/SMART-HAPTICS.md).
- **A new 3D controller.** Drawn from a new, far more detailed model with real light, shadows, reflections and engraving: it looks like a photograph and turns under your hand. Pressed keys, sticks and triggers glow and light up the shell around them, and rings of light run over the grip that vibrates.
  - It is drawn on a thread of its own, so the window stays fluid, at up to 60 pictures a second instead of 30, with about half the processor time of 2.2.0. While it moves it takes about 32 MiB more memory. At rest nothing is drawn, and the memory is given back after ten seconds.
  - Nothing at all is drawn while the window is minimised, in the notification area, or covered by a game or another window.
  - It uses the graphics chip that needs the least power, so the one your game runs on is left alone. If a driver fails, Windows' software renderer takes over, and then the 2D view.
- **A calmer window around it.** The controller stands free on a stage that lights the whole window in the colour of its light bar. Boxes within boxes are gone: soft glass surfaces, one status strip, one bar for profile and active inputs, and a line under every page title that says what the page is for. Persian text is set in Vazirmatn throughout. All five themes follow, and high contrast draws every edge in white.
- **Large view** and **Test display** are icons next to the 2D | 3D switch.
- Settings: if another program holds the settings file while the app starts, the app waits for it. Before, it took the file for damaged and went back to the older backup.
- English: the line that says how many packets a second the game sends to the controller is translated too; before, it stayed in Persian.
- All pages stay in view in the side menu, also in a low window; before, the last one could be cut off.
- DSU: slot 0 is reported as empty while no controller is connected.
- An error that repeats is shown and logged once a minute instead of every time.

## 2.2.2 — 2026-12-22

- **Test HD haptics** also works while native haptics is on, over USB and through the Bluetooth bridge. The pattern plays on the same output games use, so it checks that path too, and it is never counted as a game's haptics. Over Bluetooth the app also checks that the pattern was really sent to the controller.
- The haptics page says when effects are paused (the red button or **Esc**) and how to resume them; before, it kept saying it was waiting for the game.
- When HidHide hides the controller from the app (it allows programs by their folder, so a portable or moved copy counts as a new one), the window says so and offers **Allow this app in HidHide**. Before, the app only waited for a controller.
- When native haptics are not ready, the haptics page and the test name the real reason: HidHide, USBip missing, no controller, or the virtual controller still starting. The answer to the HidHide prompt is shown too.

## 2.2.1 — 2026-12-22

- The live preview keeps moving while native haptics is on, over USB and Bluetooth. It only reads the controller and never sends it anything, so the game's haptics and triggers are not affected, and it stops reading while the window is minimised.

## 2.2.0 — 2026-12-22

- **New look.** The 3D controller has studio lighting, reflections, soft contact shadows, light spilling from the light bar and keys that glow in their own colours. It turns smoothly, keeps turning when you let go, and stands still at once with **Reduce motion**. Both the 2D and 3D previews stand on a lit stage that follows your accent colour.
- The rest of the app follows: glass panels over ambient light, accent gradients, filled charts, and quieter secondary buttons so the main action on each page stands out. Dark, light, black, high-contrast and glass themes are all covered.
- Light theme: captions on accent buttons are white; they were dark on blue.
- Opening the app while it is already running, minimised or in the notification area now brings its window forward instead of showing a message.
- A HidHide command-line tool that never answers can no longer freeze the Bluetooth bridge; it is stopped after a time limit and logged.
- An error while the controller is being turned off is reported instead of closing the app.
- The game search box shows a hint, and the Status page and compact-view button have icons of their own.
- Tests: ten engine checks run against a simulated DualSense, and CI records a dump if a test hangs.

## 2.1.5 — 2026-12-20

- Light theme: the 2D controller photo now has a transparent background and its own soft shadow, so light panels no longer show a dark box. Switch thumbs and slider knobs stay white on their accent.
- The preview's **2D | 3D** choice is a two-part switch that highlights the view on screen; before, the button showed the view you would switch to.
- English: status lines are translated before they are shown and skipped when unchanged, and translated text blocks stay plain. Idle allocation fell from 812 to 133 KiB/s and private memory from 52 to 44 MiB without a controller ([measurements](https://github.com/basiliemami1-art/dualsense-studio/blob/main/docs/PERFORMANCE.md)).
- After the 3D model is first shown, spare GC memory is returned once the app is calm (no game, no test display, controller at rest).
- Each of the 257 regression checks is its own xUnit test, so one failure no longer hides the rest; CI reports line and branch coverage of `Models` and `Services`.

## 2.1.4 — 2026-12-20

- Share Haptic Studio patches using **Import patch** and **Export patch**. Try [Coast, Snap, Drizzle or Undertow](https://basiliemami1-art.github.io/dualsense-studio/#patches).
- Validate format, size and every tuning value before applying a file. Existing presets and per-device calibration remain available.
- Fix a Windows shutdown error in the single-instance guard and prevent repeated disposal of HID buffers during Bluetooth tests.
- Add bilingual screenshot tests, a repeatable performance run and automated verification of release signatures and package metadata.

## 2.1.3 — 2026-12-20

- Unified executable, installer and data paths around `DualSenseStudio` (`DualSenseStudio.exe`, `%AppData%\DualSenseStudio`), with automatic one-time migration of settings, game library and covers from `%LocalAppData%\GenericPad`.
- Removed 51 MB of tracked binaries from Git; `scripts/ensure-sdl3.ps1` automatically fetches and SHA-256 verifies official `SDL3.dll` (`3.4.20`) on build.
- Added cryptographic SLSA build provenance attestations (`gh attestation verify`), CodeQL C# static security analysis, Dependabot updates and least-privilege workflow permissions.
- Integrated xUnit regression execution into CI alongside bilingual WPF layout checks, automated `CHANGELOG.md` release notes publishing, community health policies (`SECURITY.md`, `CODE_OF_CONDUCT.md`, `THIRD-PARTY-NOTICES.md`) and Scoop / Winget (`1.9.0`) manifests.

## 2.1.2 — 2026-12-19

- Introduced the Pulse icon for DualSense Studio in the title bar, executable, notification area and installer. Windows can select from 15 sizes between 16 and 256 pixels.

## 2.1.1 — 2026-12-19

- Switches now show on at the right and off at the left in both Persian and English. Row layout follows the language.
- Added WPF regression checks for physical thumb positions in both languages.

## 2.1.0 — 2026-12-19

- Rebuilt the rotatable controller with layered grips, concave thumbsticks, tapered touch surface, shoulder labels, pivoting triggers, microphone feedback and a rear view.
- Added keyboard camera controls and automatic framing during rotation.
- Reduced photo decoding, deferred hidden geometry, reused unchanged input snapshots and replaced thread-heavy process enumeration.
- Added memory reporting and a one-time, optional soft working-set request while disconnected. The input loop has no hard memory cap.

## 2.0.1 — 2026-12-18

- Redesigned the 3D controller with sculpted grips, marked buttons, accent lighting and live input in the large preview.
- Fixed the end of short haptic replays mixing in live rumble. Reset the sweep meter on disconnect.
- Added cancellation, stereo replay, large preview and optional 1,000-cycle USB/IP regression checks.

## 2.0.0 — 2026-12-18

### Haptic Studio
- New Studio page: ADSR envelope, separate left/right frequency and gain, texture, three-band EQ, ceiling and hold, with a live spectrum, presets, A/B compare, a 6-second recording and replay.
- The patch is saved in the active profile and shapes plain game rumble in compatibility mode and on the Bluetooth bridge.

### Interface
- Collapsible sidebar, compact view, floating overlay, settings search (Ctrl+F), undo and redo (Ctrl+Z / Ctrl+Y).
- Stick accuracy plot, 3D gyroscope view, haptic and trigger previews, Vazirmatn font for Persian.
- Themes: Dark, Light, OLED, High contrast, Mica and Acrylic, a custom accent and an option to follow the controller light.
- Minimise to the system tray, with a right-click menu; the icon comes back after Explorer restarts.
- *Stop effects* keeps the profile's settings and offers *Resume effects*.

### Games and controllers
- A cover image per game; the app keeps its own copy.
- The game library saves atomically, keeps a backup and sets a damaged file aside.
- A second DualSense can play as player 2 with its own virtual controller and standard rumble.

### Reliability
- The Bluetooth haptic queue adds cushion when packets arrive with sustained jitter.
- USB/IP disconnects no longer race the audio stream; game audio capture runs on its own thread.
- Status shows CPU use, input rate and processing time with P50/P95/P99; diagnostics export.

### Project
- WPF interface checks in both languages run in CI; 253 regression checks in total.

## 1.7.0 — 2026-12-03

### Haptics
- Timed rumble: every game rumble command is rendered at the sample it arrived, so pulses shorter than a Bluetooth packet are no longer lost and the spacing of hits is kept.
- New *Rich* haptic style: an attack click on sudden hits, pitch that follows strength, and subtle texture. *Classic* (two fixed sines) remains available.
- Frequency sweep test (30–400 Hz, 14 steps) and selectable heavy/light frequencies to tune the haptics to your controller.
- Experimental game-audio texture: the bass of the foreground game's own audio (per-process loopback, never other apps) is added only while the game is rumbling.

### Triggers
- *Weapon* trigger mode (effect 0x25): R2 breaks with a click like a gun trigger; L2 keeps its resistance zone.
- *Trigger rumble* mode (effect 0x26): the triggers vibrate with the game's rumble.

### Controllers and emulators
- Virtual DualShock 4 as an alternative to Xbox 360, so games show PlayStation button prompts.
- DSU motion server (cemuhook protocol, 127.0.0.1:26760) for Cemu, Dolphin and Switch emulators.

### App
- Full English interface; language selectable on the Status tab (Automatic follows Windows, or a Persian keyboard).
- The input engine restarts itself after an error, with back-off.
- Settings keep a backup; an unreadable settings file is kept aside and the backup is loaded.
- Error log at `%LocalAppData%\GenericPad\logs\app.log`, with a button on the Status tab.
- The list of known DualSense games ships in `Data/games.json`; `%LocalAppData%\GenericPad\known-games.json` adds to it without a new build.
- Updates come from GitHub Releases.

### Project
- Published on GitHub with CI, tagged releases built by GitHub Actions, optional code signing, and a project website.
- Large classes split into smaller files; 35 new regression checks (222 in total).

## 1.6.3
- Haptic quality improvements.

## 1.6.2
- Fixes and refinements.

## 1.6.1
- Fresher haptics over Bluetooth; separate trigger zones for L2 and R2.

## 1.6
- Closer to the PS5 in native mode.

## 1.5.1
- Fixes.

## 1.5
- Mode per game, battery features and the installer.

## 1.4
- HD haptics without USB, gyro aiming and DualSense Edge profiles.

## 1.3
- Native haptics.

## 1.1
- First public feature set.
