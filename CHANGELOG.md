# Changelog

All notable changes to DualSense Studio. The full Persian history is in [README.fa.md](README.fa.md).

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
