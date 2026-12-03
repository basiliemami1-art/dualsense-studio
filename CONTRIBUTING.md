# Contributing to DualSense Studio

Thanks for helping. Bug reports, game compatibility reports, translations and code are all welcome.

## Reporting a problem

Open an [issue](https://github.com/basiliemami1-art/dualsense-studio/issues/new/choose) and include:

- the app version (Status tab) and Windows version;
- USB or Bluetooth, DualSense or DualSense Edge;
- the game and the mode you used (compatibility or native);
- the log from `%LocalAppData%\GenericPad\logs\app.log` (Status tab › *Open log*).

## Building

Requires Windows and the .NET 10 SDK.

```powershell
dotnet build src/GenericPad.App/GenericPad.App.csproj -c Release
dotnet run --project tests/GenericPad.Tests/GenericPad.Tests.csproj -c Release -- --ci
```

All regression checks must pass before a pull request is merged; CI runs the same command.

## Pull requests

- Keep each pull request to one change, and describe how you tested it (with a controller if it touches input,
  haptics or triggers).
- Add a regression check in `tests/GenericPad.Tests` when you fix a bug or add behaviour that can be tested
  without hardware.
- User-visible text is written in Persian in the source and translated in
  [`Localization/en.json`](src/GenericPad.App/Localization/en.json); add an entry there for every new string.
- Do not bundle or install drivers; the app only links to ViGEmBus, usbip-win2 and HidHide.

## Adding a game

Known DualSense games, non-game apps and conflicting tools are listed in
[`src/GenericPad.App/Data/games.json`](src/GenericPad.App/Data/games.json). A pull request that adds a game
should name the executable and say whether the game supports DualSense haptics or adaptive triggers.

By contributing you agree that your work is released under the [MIT license](LICENSE).
