<p align="center">
  <img src="src/DualSenseStudio.App/Assets/dualsense-pulse-app.png" width="96" height="96" alt="DualSense Studio icon">
</p>

<h1 align="center">DualSense Studio</h1>

<p align="center">
  PS5 DualSense & DualSense Edge HD haptics, adaptive triggers and gyro for Windows — over USB and Bluetooth.
</p>

<p align="center">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/basiliemami1-art/dualsense-studio?color=53E6B6&label=release"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/codeql.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/basiliemami1-art/dualsense-studio/total?color=7FD8FF"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-blue"></a>
  <img alt="Windows 10/11 x64" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4">
</p>

<p align="center">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Setup.exe"><b>Download installer</b></a> ·
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip">Portable zip</a> ·
  <a href="https://basiliemami1-art.github.io/dualsense-studio/">Website</a> ·
  <a href="https://github.com/basiliemami1-art/dualsense-studio/discussions">Discussions</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="README.fa.md">فارسی</a>
  <br><sub>The installer is <b>not code-signed</b> and <b>installs no drivers</b> · SHA-256 checksums on the <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest">release page</a> · <a href="#verifying-the-download">how to check the file</a></sub>
</p>

A free, open-source Windows app that makes the PlayStation 5 **DualSense** and **DualSense Edge** feel at home on PC: voice-coil HD haptics synthesized from ordinary game rumble, custom waveform shaping in **Haptic Studio**, adaptive triggers, gyro aiming, DSU motion for emulators, Edge back buttons and profiles, and a **native mode** that hands the controller straight to DualSense-enabled games — over USB *and* over Bluetooth.

The interface is available in **English and Persian** (*Status* tab › *Language*; *Automatic* follows the Windows display language).

### Two kinds of haptics: which one does your game get?

| | **Compatibility mode** | **Native mode** |
|---|---|---|
| **Games** | Most PC games (made for Xbox / XInput controllers) | Games with built-in DualSense support |
| **What you feel** | The game's standard rumble, rebuilt by the app as voice-coil HD haptics | The game's own authored DualSense haptics, speaker audio and adaptive triggers |
| **USB** | Yes (needs ViGEmBus) | Yes, directly (no drivers needed) |
| **Bluetooth** | Yes (needs ViGEmBus) | Yes, via virtual wired DualSense (usbip-win2 + HidHide) |

Compatibility mode does not invent the bespoke effects a game developer authored for PS5; only native mode passes those through. Full breakdown: [What you get, by game and connection](#what-you-get-by-game-and-connection).

<p align="center">
  <a href="https://basiliemami1-art.github.io/dualsense-studio/#video"><img src="site/assets/promo-readme.jpg" width="820" alt="Watch the one-minute DualSense Studio video"></a>
  <br><sub><b><a href="https://basiliemami1-art.github.io/dualsense-studio/#video">Watch the 1-minute explainer</a></b> · 3D preview, Haptic Studio and native mode over Bluetooth · <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/download/v2.1.2/dualsense-studio-promo.mp4">Direct MP4</a></sub>
</p>

## How it compares

| Capability | **DualSense Studio** | **DS4Windows** | **DSX (Steam)** | **Steam Input** |
|---|---|---|---|---|
| **License & price** | Free & MIT open source | Free & open source (archived) | Paid / proprietary | Free (requires Steam) |
| **Bluetooth HD voice-coil haptics from XInput rumble** | Yes (sample-timed 0x39 synthesis + Rich DSP) | Standard motor emulation | Paid DLC / audio-to-haptics | Standard rumble |
| **Native DualSense haptics, speaker & triggers over Bluetooth** | Yes (built-in `usbip-win2` virtual USB bridge) | No | Separate paid virtual DualSense DLC | Partial (no speaker / game-dependent) |
| **Haptic Studio (ADSR, L/R pitch, 3-band EQ, live spectrum, A/B)** | Built-in | No | No | No |
| **Adaptive trigger modes (Weapon click, trigger rumble, L2/R2 zones)** | Built-in | Basic | Built-in | Per-game Steam configs |
| **Telemetry, ads or bundled kernel drivers** | None (zero telemetry, installs no drivers) | Installs drivers during setup | Steam client / background services | Runs inside Steam client |

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="site/assets/screen-studio-en.jpg" alt="Haptic Studio with live spectrum, ADSR envelope and 3D controller preview"><br><sub><b>Haptic Studio</b> — ADSR envelope, L/R tuning, 3-band EQ, 6 s replay and 3D input preview</sub></td>
    <td width="50%"><img src="site/assets/screen-haptics-en.jpg" alt="HD haptics, adaptive triggers and frequency sweep settings"><br><sub><b>Haptics & Triggers</b> — sample-timed Bluetooth HD haptics, 30–400 Hz sweep and Weapon trigger</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="site/assets/screen-controls-en.jpg" alt="Live controller input monitor and profile controls"><br><sub><b>Controls & Profiles</b> — virtual Xbox 360 / DualShock 4, gyro aiming and DualSense Edge slots</sub></td>
    <td width="50%"><img src="site/assets/screen-accuracy-en.jpg" alt="Stick radial deadzone accuracy and gyroscope tilt plots"><br><sub><b>Accuracy & Diagnostics</b> — raw stick circularity, radial deadzone curve and 3D tilt monitor</sub></td>
  </tr>
</table>

## Features

- **Compatibility mode for XInput games**: DualSense input → virtual Xbox 360 *or* DualShock 4 controller (via ViGEmBus), with the game's rumble routed back to the DualSense.
- **Voice-coil HD haptics without USB**: game rumble is synthesized into the DualSense's voice-coil actuators over Bluetooth (report `0x39`) or USB (audio channels 3–4).
  - Sample-accurate timing preserves pulses shorter than a Bluetooth packet.
  - *Rich* DSP style with attack transient clicks, dynamic pitch tracking and subtle harmonic texture, plus a 30–400 Hz frequency sweep.
  - **Haptic Studio**: ADSR envelope, independent L/R frequency and gain, 3-band EQ, limiter ceiling, live FFT spectrum, A/B slot compare and 6-second stereo replay.
  - Optional *game-audio texture* (experimental): mixes in bass from the foreground game's own audio (Windows 10 2004+ per-process WASAPI loopback — never music or browsers) only while the game rumbles.
- **Adaptive triggers** in compatibility mode: resistance presets, custom L2/R2 zones per profile, *Weapon* (R2 breaks with a crisp mechanical click) and *trigger rumble*.
- **Native mode**: DualSense-enabled games drive haptics, adaptive triggers, light bar and speaker directly — over USB natively, or over Bluetooth via a virtual wired DualSense (`usbip-win2` + `HidHide`). Games are detected and learned automatically, or configured per game with custom cover art.
- **Gyro aiming** (gyro → right stick with calibration) and a **DSU motion server** (cemuhook UDP protocol on `127.0.0.1:26760`) for Cemu, Dolphin and Switch emulators.
- **DualSense Edge** back buttons and four profiles switched with `Fn + D-pad`, plus 2-player support (a second DualSense gets its own virtual pad and rumble).
- Battery alerts, idle Bluetooth power-off, PS5-style mic mute LED, controller microphone/headphone routing, system-tray mode, and automatic input-engine recovery.

## Install

### Option 1 — Per-user installer (recommended)

Download [`DualSenseStudio-win-Setup.exe`](https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Setup.exe) from the [latest release](https://github.com/basiliemami1-art/dualsense-studio/releases/latest) and run it.
- Installs per user (no UAC / admin prompt) to `%LocalAppData%\DualSenseStudio`; uninstall anytime from **Windows Settings › Apps**.
- Background delta updates come from this repository's GitHub Releases (configurable via `UpdateSource`).

### Option 2 — Portable zip or Scoop

- **Portable zip:** extract [`DualSenseStudio-win-Portable.zip`](https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip) and run from any folder.
- **Scoop:**
  ```powershell
  scoop install https://raw.githubusercontent.com/basiliemami1-art/dualsense-studio/main/packaging/scoop/dualsense-studio.json
  ```
- **Winget:** manifest files are maintained in [`packaging/winget/`](packaging/winget/) (`basiliemami1-art.DualSenseStudio`).

### Optional driver prerequisites

DualSense Studio **bundles and installs no drivers**. The *Status* tab detects which optional prerequisites are present and links to their official releases:
- [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) — virtual Xbox 360 / DualShock 4 controller (compatibility mode)
- [usbip-win2](https://github.com/vadimgrn/usbip-win2/releases) — virtual wired DualSense for native haptics & speaker over Bluetooth
- [HidHide](https://github.com/nefarius/HidHide/releases) — hides the Bluetooth DualSense from games while native bridge is active

### Verifying the download

The installer is currently **not code-signed** (see [`packaging/README.md`](packaging/README.md) for open-source signing road map). Compare your file's SHA-256 against `SHA256SUMS.txt` on the [release page](https://github.com/basiliemami1-art/dualsense-studio/releases/latest):

```powershell
Get-FileHash .\DualSenseStudio-win-Setup.exe -Algorithm SHA256
gh attestation verify .\DualSenseStudio-win-Setup.exe -R basiliemami1-art/dualsense-studio
```

Every release is built reproducibly from tagged source by the public [Release workflow](https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/release.yml) and carries a cryptographic SLSA build provenance signature ([GitHub Artifact Attestations](https://github.com/basiliemami1-art/dualsense-studio/attestations)). If Windows SmartScreen warns on an unsigned build, choose **More info › Run anyway** (or use the portable zip).

## Which mode?

| You play… | Recommended setup |
|---|---|
| XInput (Xbox-controller) PC games | Compatibility mode (native haptics **off**), HD haptics **on** |
| Games that display PlayStation button prompts | Compatibility mode with *Virtual controller: DualShock 4* |
| Games with native DualSense support | Native mode — over USB directly, or over Bluetooth with `usbip-win2` + `HidHide` |
| Emulators with motion controls (Cemu, Dolphin, etc.) | Enable the DSU server and add `127.0.0.1:26760` in the emulator |

In Steam, turn **Steam Input off** for games you run through DualSense Studio.

### What you get, by game and connection

| Game | Connection | Haptics | Adaptive triggers | Needs |
|---|---|---|---|---|
| Xbox-controller game (compatibility) | USB or Bluetooth | HD haptics synthesized from game rumble | App presets (resistance, Weapon, trigger rumble) | ViGEmBus |
| DualSense game (native) | USB | The game's own | The game's own + light bar & speaker | Nothing extra |
| DualSense game (native) | Bluetooth | The game's own via virtual USB DualSense | The game's own + light bar & speaker | usbip-win2 + HidHide |
| DualSense game, without usbip-win2 | Bluetooth | Use compatibility mode for HD haptics from rumble | App presets | ViGEmBus |

## Interface guide (2.1)

- **3D controller preview**: select **3D** (and **Large view** to expand). Drag or use arrow keys to rotate, scroll to zoom, `End` to view the rear paddles, and `Home` or double-click to reset framing. **Test display** simulates live inputs.
- **Navigation & productivity**: collapse the sidebar via the menu button, switch to compact monitor mode from the title bar, search any setting with `Ctrl+F`, and undo/redo changes with `Ctrl+Z` / `Ctrl+Y`.
- **Game covers**: in **Games**, click a card's initials to pick a local PNG/JPEG cover (right-click to remove).
- **Status & memory saver**: *Status* plots app CPU, loop rate and P50/P95/P99 processing time (RAM shows resident working set; GC heap shows managed memory). *Memory saver* compacts idle startup allocations once without imposing a hard cap during gameplay.

## Customising the game list

Built-in DualSense games, non-game apps and tools ship in [`src/DualSenseStudio.App/Data/games.json`](src/DualSenseStudio.App/Data/games.json). Add your own entries without rebuilding in `%AppData%\DualSenseStudio\known-games.json` (`nativeGames`, `notGames`, `tools`). Settings and game covers from older releases (`%LocalAppData%\GenericPad`) migrate automatically on first launch.

## Build and test

Requires Windows 10/11 (x64) and the **.NET 10 SDK** (`.NET 8` runtime is also used when packing Velopack installers via `vpk`). No binaries or DLLs are stored in Git — [`scripts/ensure-sdl3.ps1`](scripts/ensure-sdl3.ps1) downloads and SHA-256 verifies official `SDL3.dll` `3.4.20` automatically on build.

```powershell
dotnet build DualSenseStudio.sln -c Release
dotnet test DualSenseStudio.sln -c Release
./scripts/test-ui.ps1
./scripts/build.ps1
```

- Set `$env:STUDIO_STRESS='1'` before running tests to exercise the optional 1,000-reconnect USB/IP audio loopback and 24-hour synthetic 48 kHz packet-clock stress checks.
- Hardware probes remain opt-in via `dotnet run --project tests/DualSenseStudio.Tests/DualSenseStudio.Tests.csproj -c Release -- --hardware` (also `--bt-haptics`, `--gyro`, `--edge`, `--bridge`, `--attach`, `--mic`).
- **Releasing**: bump `<Version>` in `src/DualSenseStudio.App/DualSenseStudio.App.csproj` and push a matching tag (`git tag v2.1.3 && git push origin v2.1.3`).
- **Translating**: Persian strings in source act as keys mapped to English in [`src/DualSenseStudio.App/Localization/en.json`](src/DualSenseStudio.App/Localization/en.json).

## Limitations

- Haptic fidelity, transport latency and DSU axis conventions can vary across titles and Bluetooth adapters; compatibility reports in [Discussions](https://github.com/basiliemami1-art/dualsense-studio/discussions) are welcome.
- Native Bluetooth bridge targets Player 1; a second DualSense runs as Player 2 in compatibility mode with standard rumble.
- ViGEmBus is retired upstream; the signed existing release is used as an optional external prerequisite.

## Privacy & security

Configuration lives locally in `%AppData%\DualSenseStudio`. The app sends **zero telemetry**; its only network request checks the configured update feed. Foreground game audio is analyzed in memory only when experimental game-audio texture is turned on and is never recorded. To report a security issue, see [`SECURITY.md`](SECURITY.md).

## License

[MIT](LICENSE) — third-party notices and protocol attributions are documented in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
