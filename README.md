<p align="center">
  <img src="src/GenericPad.App/Assets/dualsense-pulse-app.png" width="96" height="96" alt="">
</p>

<h1 align="center">DualSense Studio</h1>

<p align="center">
  PS5 DualSense haptics, adaptive triggers and gyro for Windows — over USB and Bluetooth.
</p>

<p align="center">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/basiliemami1-art/dualsense-studio?color=53E6B6&label=release"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/basiliemami1-art/dualsense-studio/total?color=7FD8FF"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-blue"></a>
  <img alt="Windows 10/11 x64" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4">
</p>

<p align="center">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Setup.exe"><b>Download installer</b></a> ·
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip">Portable zip</a> ·
  <a href="https://basiliemami1-art.github.io/dualsense-studio/">Website</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="README.fa.md">فارسی</a>
  <br><sub>The installer is <b>not code-signed</b> and <b>installs no drivers</b> · SHA-256 checksums on the <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest">release page</a> · <a href="#verifying-the-download">how to check the file</a></sub>
</p>

### Two kinds of haptics: which one does your game get?

| | **Compatibility mode** | **Native mode** |
|---|---|---|
| Games | Most PC games (made for Xbox controllers) | Games with DualSense support |
| What you feel | The game's ordinary rumble, rebuilt by the app as HD haptics | The game's own DualSense haptics and adaptive-trigger effects |
| USB | Yes (needs ViGEmBus) | Yes, directly |
| Bluetooth | Yes (needs ViGEmBus) | Needs usbip-win2 + HidHide |

Compatibility mode does not create the effects a developer made for the DualSense; only native mode passes
those through. Details per connection: [What you get](#what-you-get-by-game-and-connection).

<p align="center">
  <a href="https://basiliemami1-art.github.io/dualsense-studio/#video"><img src="site/assets/promo-readme.jpg" width="820" alt="Watch the one-minute DualSense Studio video"></a>
  <br><sub><b><a href="https://basiliemami1-art.github.io/dualsense-studio/#video">Watch the 1-minute video</a></b> · how it works, including native mode through a virtual USB DualSense · <a href="site/assets/dualsense-studio-promo.mp4">MP4</a></sub>
</p>

A Windows app that makes the PlayStation 5 DualSense and DualSense Edge feel at home on PC:
HD haptics from ordinary game rumble, adaptive triggers, gyro aiming, Edge back buttons and profiles,
and a "native" mode that hands the controller straight to games with real DualSense support — over
USB *and* over Bluetooth.

The interface is available in **English and Persian** (Status tab › Language; *Automatic* follows the
Windows display language).

## Using the 2.1 interface

The 3D preview accepts arrow keys while focused. End shows the rear and Home resets the camera. On the status page, RAM is the resident working set including shared pages. GC heap is the managed subset tracked by .NET and may include nonresident data.

Memory saver defaults to on. After an idle startup without active controls, games or haptic streams it compacts managed startup data and makes one soft working-set request to Windows. It never enforces a hard limit. Real usage varies with drivers, display scale and active features. Change the setting and restart to opt out.

Select **3D** and then **Large view** for a live, enlarged controller. Drag to rotate, scroll to zoom and double-click to reset. **Test display** simulates the controls on screen.

For the optional loopback stress test set `$env:STUDIO_STRESS='1'` in PowerShell before running the regression suite. It exercises 1,000 simulated USB/IP reconnects with audio and advances a synthetic 48 kHz packet clock by 24 hours. Run `./scripts/test-ui.ps1` separately for the bilingual WPF checks.

- Use the menu button to collapse the sidebar. The first button next to the window controls switches to a compact controller monitor.
- **Accuracy** shows raw stick positions and the configured deadzone. **Gyroscope** estimates tilt from the accelerometer while gyro or DSU is active.
- **Haptics** plots left and right peak levels. **Triggers** previews custom and weapon resistance. **Native mode** contains Bluetooth bridge settings.
- In **Games**, select the initials on a card to choose a local PNG or JPEG. Right-click the cover to remove it. The app keeps its own copy, so the original can be moved or deleted.
- **Status** plots app CPU usage, input loop rate and average processing time. The processing graph excludes transport and game latency.

## Features

![DualSense Studio controls tab with a live controller preview](site/assets/screen-controls-en.jpg)

- **Compatibility mode** for XInput games: DualSense input → virtual Xbox 360 *or* DualShock 4
  controller (ViGEmBus), with the game's rumble sent back to the DualSense.
- **HD haptics without USB**: game rumble is synthesised into the DualSense's voice-coil haptics over
  Bluetooth (report 0x39) or USB (audio channels 3–4).
  - Every rumble command is placed at its own sample, so pulses shorter than a Bluetooth packet are kept.
  - *Rich* style: an attack click on sudden hits, pitch that follows strength, and subtle texture.
  - A 30–400 Hz frequency sweep lets you tune the heavy and light frequencies to your controller.
  - Optional *game-audio texture* (experimental): the bass of the foreground game's own sound — never
    other apps — is mixed in, and only while the game is rumbling (per-process loopback, Windows 10 2004+).
- **Adaptive triggers** in compatibility mode: resistance presets, custom L2/R2 zones, *Weapon*
  (R2 breaks with a click like a gun trigger) and *trigger rumble* (triggers buzz with game rumble).
- **Native mode**: games with DualSense support drive the controller themselves (haptics, adaptive
  triggers, light bar, speaker). On Bluetooth, a virtual wired DualSense (usbip-win2) carries everything the
  game authored to the real pad. Games are detected and learned automatically, or set per game.
- **Gyro aiming** (gyro → right stick, with calibration) and a **DSU motion server** (cemuhook protocol on
  127.0.0.1:26760) for emulators such as Cemu, Dolphin and Switch emulators.
- **DualSense Edge**: back buttons, four profiles switched with Fn + D-pad, per-profile settings.
- Battery warnings, idle power-off, PS5-style mute button, controller microphone and headphone routing.
- Robustness: the input engine restarts itself after an error, settings keep a backup, and errors are logged
  to `%LocalAppData%\GenericPad\logs\app.log`.

## Install

1. Download `DualSenseStudio-win-Setup.exe` from the [latest release](https://github.com/basiliemami1-art/dualsense-studio/releases/latest) and run it.
   It installs per user (no admin) to `%LocalAppData%\DualSenseStudio`; uninstall from Settings › Apps.
2. The app installs **no drivers**. The *Status* tab shows which optional prerequisites are present and
   links to their official pages:
   - [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) — virtual Xbox 360 / DualShock 4 (compatibility mode)
   - [usbip-win2](https://github.com/vadimgrn/usbip-win2/releases) — virtual wired DualSense for native haptics over Bluetooth
   - [HidHide](https://github.com/nefarius/HidHide/releases) — hides the Bluetooth pad from games in native mode
3. Updates come from this repository's GitHub Releases: they download in the background and install on
   *Install and restart* or when the app closes. `UpdateSource` in `settings.json` can point elsewhere.

Prefer not to install? The [portable zip](https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip) runs from any folder.

### Verifying the download

The installer is **not code-signed**, and it **installs no drivers** (the optional ones above come from their
own pages). If you'd rather not run an unsigned installer, use the portable zip. Either way, compare the file's
SHA-256 with the one listed for it on the [release page](https://github.com/basiliemami1-art/dualsense-studio/releases/latest) (also in `SHA256SUMS.txt`):

```powershell
Get-FileHash .\DualSenseStudio-win-Setup.exe -Algorithm SHA256
```

A matching checksum shows the file is exactly the one the release published; it does not prove who built it
the way a signature would. Every release is built from the tagged source by the public
[Release workflow](https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/release.yml). If you
decide to run it and SmartScreen warns, choose *More info › Run anyway*.

## Which mode?

| You play… | Use |
|---|---|
| XInput (Xbox-controller) games | Compatibility mode (native haptics **off**), HD haptics on |
| Games that show PlayStation prompts | Compatibility mode with *Virtual controller: DualShock 4* |
| Games with DualSense support (haptics/adaptive triggers) | Native mode — over USB directly, over Bluetooth with usbip-win2 + HidHide |
| Emulators with motion controls | Turn on the DSU server and add `127.0.0.1:26760` in the emulator |

In Steam, turn **Steam Input off** for games you run through this app.

### What you get, by game and connection

How the app is designed to work in each case:

| Game | Connection | Haptics | Adaptive triggers | Needs |
|---|---|---|---|---|
| Xbox-controller game (compatibility) | USB or Bluetooth | HD haptics made from the game's rumble | The app's presets (resistance, Weapon, trigger rumble) | ViGEmBus |
| DualSense game (native) | USB | The game's own | The game's own, plus its light bar | Nothing extra |
| DualSense game (native) | Bluetooth | The game's own, through a virtual USB DualSense | The game's own, plus its light bar | usbip-win2 + HidHide |
| DualSense game, without usbip-win2 | Bluetooth | Not the game's own: use compatibility mode for HD haptics from its rumble | The app's presets | ViGEmBus |


## Customising the game list

Known DualSense games, non-game apps and conflicting tools ship in
[`src/GenericPad.App/Data/games.json`](src/GenericPad.App/Data/games.json). You can add entries without a
new build in `%LocalAppData%\GenericPad\known-games.json` (same keys: `nativeGames`, `notGames`, `tools`).

## Build and test

Requires the .NET 10 SDK on Windows. The Velopack packaging tool (`vpk`) is restored from
`.config/dotnet-tools.json` and needs the .NET 8 runtime.

```powershell
dotnet build src/GenericPad.App/GenericPad.App.csproj -c Release
dotnet run --project tests/GenericPad.Tests/GenericPad.Tests.csproj -c Release
./scripts/build.ps1
```

- The tests are a console program of regression checks. `-- --ci` skips checks that need local audio devices.
  Hardware probes are opt-in: `--hardware`, `--bt-haptics`, `--gyro`, `--edge`, `--bridge`, `--attach`, `--mic`.
- `build.ps1` publishes to `artifacts/publish` and creates Setup.exe, a portable zip and update packages in
  `artifacts/releases`. Options: `-SkipInstaller`, `-UpdateFeed <folder|https URL|GitHub repo URL>` (default:
  the GitHub repo of the `origin` remote), `-SignParams "<signtool arguments>"`.

### Releasing

1. Bump `<Version>` in `src/GenericPad.App/GenericPad.App.csproj`.
2. Push a matching tag, e.g. `git tag v2.1.2 && git push origin v2.1.2`.
3. The *Release* workflow tests, builds and publishes the GitHub release with delta updates.
   For code signing, add repository secrets `SIGN_PFX_BASE64` (base64 of a .pfx) and `SIGN_PFX_PASSWORD`.

### Translating

Persian text in the source is the key; [`Localization/en.json`](src/GenericPad.App/Localization/en.json)
maps it to English (`{0}` placeholders keep values). The UI is translated where text reaches the screen,
so new strings only need an entry in `en.json`.

## Limitations

- Haptic quality, latency and the DSU axis mapping have not been measured with every game or emulator; reports
  are welcome.
- Only one controller is supported at a time.
- ViGEmBus is retired upstream; the existing driver is used as is.

## Privacy

Settings live in `%LocalAppData%\GenericPad`. The app sends no data; its only network access is checking the
update feed. Game audio is analysed in memory only when the game-audio texture is enabled and is never recorded.

## License

MIT — see [LICENSE](LICENSE). Third-party components and adapted code are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
