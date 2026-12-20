# Contributing to DualSense Studio

Thanks for helping! Bug reports, game compatibility reports, Haptic Studio presets, translations and code are all welcome.
Please review our [Code of Conduct](CODE_OF_CONDUCT.md) and report security issues privately under [SECURITY.md](SECURITY.md).

## Reporting a problem

Open an [issue](https://github.com/basiliemami1-art/dualsense-studio/issues/new/choose) (or start a thread in [Discussions](https://github.com/basiliemami1-art/dualsense-studio/discussions) for setup questions) and include:

- the app version (Status tab) and Windows version;
- USB or Bluetooth, DualSense or DualSense Edge;
- the game and the mode you used (compatibility or native);
- the log from `%AppData%\DualSenseStudio\logs\app.log` (Status tab › *Open log*).

## Building and testing

Requires Windows 10/11 (x64) and the .NET 10 SDK. Native `SDL3.dll` (3.4.20) is automatically downloaded and SHA-256 verified on the first build by [`scripts/ensure-sdl3.ps1`](scripts/ensure-sdl3.ps1).

```powershell
dotnet build DualSenseStudio.sln -c Release
dotnet test DualSenseStudio.sln -c Release
./scripts/test-ui.ps1
```

All xUnit regression suites and bilingual WPF layout checks must pass before a pull request is merged; CI runs the exact same commands.

## Pull requests

- Keep each pull request focused on one change, and describe how you tested it (with a controller if it touches input, haptics or triggers).
- Add a regression check in `tests/DualSenseStudio.Tests` when you fix a bug or add behaviour that can be tested without hardware.
- User-visible text is written in Persian in the source and translated in [`src/DualSenseStudio.App/Localization/en.json`](src/DualSenseStudio.App/Localization/en.json); add an entry there (preserving `{0}` placeholders) for every new string.
- Do not bundle or install drivers or commit `.dll`/`.exe` binaries; the app links users to official `ViGEmBus`, `usbip-win2` and `HidHide` releases.

## Adding a game

Known DualSense games, non-game apps and conflicting tools are listed in [`src/DualSenseStudio.App/Data/games.json`](src/DualSenseStudio.App/Data/games.json). A pull request that adds a game should name the executable (without `.exe`) and state whether the game supports native DualSense haptics or adaptive triggers.

By contributing you agree that your work is released under the [MIT license](LICENSE).
