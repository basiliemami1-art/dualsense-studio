<picture>
  <source media="(prefers-color-scheme: light)" srcset="site/assets/banner-light.jpg">
  <img src="site/assets/banner-dark.jpg" width="100%" alt="DualSense Studio • Windows • USB + Bluetooth">
</picture>

<h1 align="center">DualSense Studio: PS5 controller haptics on Windows</h1>

<p align="center">A free, open-source app that brings DualSense haptic feedback to PC games over <strong>Bluetooth or USB</strong>, sets the adaptive triggers and adds gyro aiming, even in games without DualSense support. Works with DualSense and DualSense Edge.</p>

<p align="center" dir="ltr">
<a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/basiliemami1-art/dualsense-studio?color=53E6B6&amp;label=release&amp;cacheSeconds=300"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/codeql.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/basiliemami1-art/dualsense-studio/total?color=7FD8FF"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-blue"></a>
  <img alt="Windows 10/11 x64" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4">
</p>

<p align="center" dir="ltr">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Setup.exe"><img width="258" src="site/assets/get-en.svg" alt="Download installer"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip"><img width="258" src="site/assets/zip-en.svg" alt="Portable ZIP"></a>
</p>

<p align="center">
  <a href="README.fa.md">فارسی</a> · <a href="https://basiliemami1-art.github.io/dualsense-studio/">Website</a> · <a href="https://basiliemami1-art.github.io/dualsense-studio/#verify">Verify download</a> · <a href="CHANGELOG.md">Changes</a> · <a href="https://github.com/basiliemami1-art/dualsense-studio/discussions">Community</a>
  <br><sub>Windows 10/11 x64 · Free under MIT · Unsigned for now · Drivers installed separately</sub>
</p>

<p align="center"><strong><a href="https://basiliemami1-art.github.io/dualsense-studio/guides/ps5-controller-tester/">Test buttons, triggers &amp; stick drift online</a></strong> · <a href="https://basiliemami1-art.github.io/dualsense-studio/guides/ps5-controller-not-vibrating-pc/">Fix missing vibration on PC</a></p>

<a href="https://basiliemami1-art.github.io/dualsense-studio/#video"><img width="100%" src="site/assets/promo-readme.jpg" alt="Watch the one-minute tour with Persian subtitles"></a>

<p align="center"><a href="https://github.com/basiliemami1-art/dualsense-studio/releases/download/v2.4.1/dualsense-studio-tour.mp4">Download MP4</a> · <a href="motion/README.md">Motion source</a></p>

## Start in three steps

![Install · Connect · Test](site/assets/guide-en.svg)

1. Run Setup or extract the portable ZIP and open `DualSense Studio.exe`.
2. Connect over USB or Bluetooth. Start with **native USB** for games with built-in DualSense support. For Xbox games, install [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) and choose compatibility mode.
3. Check **Controls** for live input. In compatibility mode, enable HD haptics and try **Studio → Play pattern**.

## Smart haptics

For games that have no DualSense support. The trigger stiffens where a gun's does and breaks as the shot goes off, and each shot of yours is one clean push in both grips: short for a pistol, deep and long for a shotgun.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="site/assets/screen-smart-en.jpg">
  <img src="site/assets/smart.webp" width="100%" alt="R2 gets stiffer until it breaks, then one shot is one push through both grips">
</picture>

- It works out your shots from the fire button, the game's own vibration and the sound of the game in front, then fits the trigger to a light, heavy or automatic weapon.
- Explosions, heartbeats, rain, wind, road, engine and gears can be added, each with its own strength and a **Try** button.
- One switch in the title bar turns it on; it is off at first. Games with their own DualSense haptics are left alone.
- It guesses, so in busy scenes it misses some shots. [How it works and what was measured](docs/SMART-HAPTICS.md) · [Pull the trigger on the website](https://basiliemami1-art.github.io/dualsense-studio/#smart)

## Haptic Studio

Choose a patch, save your current settings in A, then select **Import patch**. Use **A/B** to compare and **Export patch** to share only the tuning values. Requires v2.1.4 or later.

[Coast](https://basiliemami1-art.github.io/dualsense-studio/assets/patches/coast.json) · [Snap](https://basiliemami1-art.github.io/dualsense-studio/assets/patches/snap.json) · [Drizzle](https://basiliemami1-art.github.io/dualsense-studio/assets/patches/drizzle.json) · [Undertow](https://basiliemami1-art.github.io/dualsense-studio/assets/patches/undertow.json) · **[Download patches](https://basiliemami1-art.github.io/dualsense-studio/#patches)**

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="site/assets/screen-studio-en.jpg">
  <img src="site/assets/studio.webp" width="100%" alt="The left grip vibrates at 85 Hz, then the right one at 238 Hz, then both">
</picture>

<details>
<summary><b>View all five screenshots</b></summary>

<table>
  <tr>
    <td colspan="2"><img src="site/assets/screen-smart-en.jpg" alt="Smart haptics page with its switch, game profiles and a strength for every effect"><br><sub><b>Smart haptics</b>: its switch, what it hears right now, four ready profiles and a strength for every effect</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="site/assets/screen-studio-en.jpg" alt="Haptic Studio with live spectrum, ADSR envelope and 3D controller preview"><br><sub><b>Haptic Studio</b>: ADSR envelope, L/R tuning, 3-band EQ, 6 s replay and 3D input preview</sub></td>
    <td width="50%"><img src="site/assets/screen-haptics-en.jpg" alt="HD haptics, adaptive triggers and frequency sweep settings"><br><sub><b>Haptics & Triggers</b>: sample-timed Bluetooth HD haptics, 30–400 Hz sweep and Weapon trigger</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="site/assets/screen-controls-en.jpg" alt="Live controller input monitor and profile controls"><br><sub><b>Controls & Profiles</b>: live 3D view, virtual Xbox 360 / DualShock 4, gyro aiming and DualSense Edge slots</sub></td>
    <td width="50%"><img src="site/assets/screen-accuracy-en.jpg" alt="Stick radial deadzone accuracy and gyroscope tilt plots"><br><sub><b>Accuracy & Diagnostics</b>: raw stick circularity, radial deadzone curve and 3D tilt monitor</sub></td>
  </tr></table>

</details>

## Choose a mode

- **Native USB** passes through the game's own haptics and triggers in supported titles. No extra driver is required.
- **Native Bluetooth** uses [usbip-win2](https://github.com/vadimgrn/usbip-win2/releases) and [HidHide](https://github.com/nefarius/HidHide/releases) for a virtual wired DualSense. Player 1 only.
- **Compatibility** converts standard rumble into HD effects over either connection. Choose virtual Xbox 360 or DualShock 4. **Smart haptics** is an extra for this mode. ViGEmBus is retired upstream.

[Game compatibility](docs/GAMES.md) · [Measured performance](docs/PERFORMANCE.md) · [Tool comparison](docs/COMPARE.md) · [Roadmap](https://github.com/users/basiliemami1-art/projects/1)

## Guides

- [DualSense haptics over Bluetooth on a PC](https://basiliemami1-art.github.io/dualsense-studio/guides/dualsense-haptics-bluetooth-pc/)
- [Connect a PS5 controller to a PC](https://basiliemami1-art.github.io/dualsense-studio/guides/connect-ps5-controller-to-pc/)
- [Adaptive triggers on a PC, with or without game support](https://basiliemami1-art.github.io/dualsense-studio/guides/dualsense-adaptive-triggers-pc/)
- [Gyro aiming and DSU motion for emulators](https://basiliemami1-art.github.io/dualsense-studio/guides/dualsense-gyro-pc-emulators/)
- [DSX, DS4Windows, Steam Input and others compared](https://basiliemami1-art.github.io/dualsense-studio/guides/dualsense-apps-compared/)

## Common questions

<details>
<summary><b>How do I switch languages?</b></summary>

Open **Status → Language**, choose English, Persian or Automatic, then press **Restart in the new language**.

</details>

<details>
<summary><b>Why do I see two controllers?</b></summary>

Check Steam Input for that game. In native Bluetooth mode, verify HidHide is hiding the physical pad from the game and allowing Studio.

</details>

<details>
<summary><b>How do I verify the files?</b></summary>

Compare SHA-256 with the [release notes](https://github.com/basiliemami1-art/dualsense-studio/releases/latest). Build attestations are available from v2.1.3.

<div dir="ltr">

```powershell
Get-FileHash .\DualSenseStudio-win-Setup.exe -Algorithm SHA256
gh attestation verify .\DualSenseStudio-win-Setup.exe --repo basiliemami1-art/dualsense-studio
```

</div>

</details>

<details>
<summary><b>Features and controls</b></summary>

## Features

- **Compatibility mode for XInput games**: DualSense input → virtual Xbox 360 *or* DualShock 4 controller (via ViGEmBus), with the game's rumble routed back to the DualSense.
- **Voice-coil HD haptics without USB**: game rumble is synthesized into the DualSense's voice-coil actuators over Bluetooth (report `0x39`) or USB (audio channels 3–4).
  - Sample-accurate timing preserves pulses shorter than a Bluetooth packet.
  - *Rich* DSP style with attack transient clicks, dynamic pitch tracking and subtle harmonic texture, plus a 30–400 Hz frequency sweep.
  - **Haptic Studio**: ADSR envelope, independent L/R frequency and gain, 3-band EQ, limiter ceiling, live FFT spectrum, A/B slot compare and 6-second stereo replay.
  - Optional *game-audio texture* (experimental): mixes in bass from the foreground game's own audio (Windows 10 2004+ per-process WASAPI loopback — never music or browsers) only while the game rumbles.
- **Smart haptics** for games without DualSense support (own on/off switch, off by default): the trigger stiffens and breaks like a gun's and fits itself to your weapon, and each shot of yours is felt as one clean push, worked out from your fire button, the game's vibration and its sound. Explosions, heartbeats, rain, wind, road, engine and gear changes can be added. Profiles can be shared as `.dshaptic` files. It guesses from sound and is sometimes wrong: [how it works](docs/SMART-HAPTICS.md).
- **Adaptive triggers** in compatibility mode: resistance presets, custom L2/R2 zones per profile, *Weapon* (R2 breaks with a crisp mechanical click) and *trigger rumble*.
- **Native mode**: DualSense-enabled games drive haptics, adaptive triggers, light bar and speaker directly — over USB natively, or over Bluetooth via a virtual wired DualSense (`usbip-win2` + `HidHide`). Games are detected and learned automatically, or configured per game with custom cover art.
- **Gyro aiming** (gyro → right stick with calibration) and a **DSU motion server** (cemuhook UDP protocol on `127.0.0.1:26760`) for Cemu, Dolphin and Switch emulators.
- **DualSense Edge** back buttons and four profiles switched with `Fn + D-pad`, plus 2-player support (a second DualSense gets its own virtual pad and rumble).
- Battery alerts, idle Bluetooth power-off, PS5-style mic mute LED, controller microphone/headphone routing, system-tray mode, and automatic input-engine recovery.

## Interface guide

- **3D controller preview**: select **3D** (the arrows next to it open the **Large view**). Drag or use arrow keys to rotate, scroll to zoom, `End` to see the back of the controller, and `Home` or double-click to reset framing. Quality (automatic, low power or high) and 30 or 60 pictures a second can be chosen; the automatic one gives up pixels before smoothness. The play icon (**Test display**) simulates live inputs. Keys, sticks and triggers glow as you press them, and rings of light run over the grip that vibrates.
- **Smart haptics**: the button in the title bar turns it on and off from every page; its own page holds the profiles, the trigger feel and the strength of every effect.
- **Simple view**: hides the advanced pages and names every hidden feature that is on; no setting changes. A short guide in five steps can be opened again at any time. Every page fits from 790 × 520 on and works with the keyboard alone.
- **Navigation & productivity**: collapse the sidebar via the menu button, switch to compact monitor mode from the title bar, search any setting with `Ctrl+F`, and undo/redo changes with `Ctrl+Z` / `Ctrl+Y`.
- **Game covers**: in **Games**, click a card's initials to pick a local PNG/JPEG cover (right-click to remove).
- **Status & memory saver**: *Status* plots app CPU, loop rate and P50/P95/P99 processing time (RAM shows resident working set; GC heap shows managed memory). *Memory saver* compacts idle startup allocations once without imposing a hard cap during gameplay.

## Customising the game list

Built-in DualSense games, non-game apps and tools ship in [`src/DualSenseStudio.App/Data/games.json`](src/DualSenseStudio.App/Data/games.json). Add your own entries without rebuilding in `%AppData%\DualSenseStudio\known-games.json` (`nativeGames`, `notGames`, `tools`). Settings and game covers from older releases (`%LocalAppData%\GenericPad`) migrate automatically on first launch.

</details>

<details>
<summary><b>Installation, Scoop and optional drivers</b></summary>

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

</details>

<details>
<summary><b>Build, test and contribute</b></summary>

## Build and test

Requires Windows 10/11 (x64) and the **.NET 10 SDK** (`.NET 8` runtime is also used when packing Velopack installers via `vpk`). No binaries or DLLs are stored in Git — [`scripts/ensure-sdl3.ps1`](scripts/ensure-sdl3.ps1) downloads and SHA-256 verifies official `SDL3.dll` `3.4.20` automatically on build.

```powershell
dotnet build DualSenseStudio.sln -c Release
dotnet test DualSenseStudio.sln -c Release
dotnet test DualSenseStudio.sln -c Release --collect:"XPlat Code Coverage" --settings tests/coverage.runsettings
./scripts/test-ui.ps1
./scripts/build.ps1
```

- Every regression check is a separate xUnit test; the coverage run writes a Cobertura report for `Models` and `Services` under `TestResults`.
- Set `$env:STUDIO_STRESS='1'` before running tests to exercise the optional 1,000-reconnect USB/IP audio loopback and 24-hour synthetic 48 kHz packet-clock stress checks.
- Hardware probes remain opt-in via `dotnet run --project tests/DualSenseStudio.Tests/DualSenseStudio.Tests.csproj -c Release -- --hardware` (also `--bt-haptics`, `--gyro`, `--edge`, `--bridge`, `--attach`, `--mic`).
- **Releasing**: bump `<Version>` in `src/DualSenseStudio.App/DualSenseStudio.App.csproj` and push a matching tag (`git tag v2.4.2 && git push origin v2.4.2`).
- **Website**: edit `site/`, run `python scripts/build-site.py`, then open `_site`. Every text is written once in both languages; the script makes a page for each.
- **Translating**: Persian strings in source act as keys mapped to English in [`src/DualSenseStudio.App/Localization/en.json`](src/DualSenseStudio.App/Localization/en.json).

</details>

[Architecture](docs/ARCHITECTURE.md) · [Contributing](CONTRIBUTING.md) · [Code signing policy](docs/CODE_SIGNING.md) · [Security](SECURITY.md) · [Conduct](CODE_OF_CONDUCT.md) · [Issues](https://github.com/basiliemami1-art/dualsense-studio/issues)

## Limitations

- Haptic fidelity, transport latency and DSU axis conventions can vary across titles and Bluetooth adapters; compatibility reports in [Discussions](https://github.com/basiliemami1-art/dualsense-studio/discussions) are welcome.
- Native Bluetooth bridge targets Player 1; a second DualSense runs as Player 2 in compatibility mode with standard rumble.
- ViGEmBus is retired upstream; the signed existing release is used as an optional external prerequisite.

## Privacy & security

Configuration lives locally in `%AppData%\DualSenseStudio`. The app sends **zero telemetry**; its only network request checks the configured update feed. Foreground game audio is analyzed in memory only when smart haptics or the experimental game-audio texture is turned on, and is never recorded. The optional red-edge heartbeat reads a few points of the game window and keeps no picture. To report a security issue, see [`SECURITY.md`](SECURITY.md).

## Code signing policy

Releases are built only by this repository's GitHub Actions workflow from tagged commits. DualSense Studio is applying for free code signing from SignPath.io, with a certificate by SignPath Foundation; until it is approved, installers are unsigned and checked with SHA-256 and build attestations. Roles, what gets signed and the privacy statement are in the [code signing policy](docs/CODE_SIGNING.md).

## License

[MIT](LICENSE) — third-party notices and protocol attributions are documented in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
