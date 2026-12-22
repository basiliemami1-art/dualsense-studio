# Changelog

All notable changes to DualSense Studio. Documentation is available in [English](README.md) and [Persian (فارسی)](README.fa.md).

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
