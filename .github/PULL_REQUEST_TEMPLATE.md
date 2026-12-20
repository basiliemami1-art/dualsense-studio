## Summary

<!-- Briefly describe what this pull request changes and why. (می‌توانید به انگلیسی یا فارسی بنویسید) -->

Closes #<!-- issue number, if applicable -->

## Changes

- 

## Verification

- [ ] `dotnet build DualSenseStudio.sln -c Release` succeeds without errors
- [ ] `dotnet test DualSenseStudio.sln -c Release` passes all regression checks
- [ ] `./scripts/test-ui.ps1` passes bilingual (English & Persian) WPF layout and interaction checks
- [ ] Every new user-facing Persian string has a matching English entry (with identical `{0}` placeholders) in [`src/DualSenseStudio.App/Localization/en.json`](../src/DualSenseStudio.App/Localization/en.json)
- [ ] No drivers or unverified third-party binaries are bundled

## Hardware Testing (if input, haptics, triggers, audio, or USB/IP changed)

- **Controller:** <!-- None (logic/UI only) / DualSense / DualSense Edge -->
- **Transport:** <!-- USB / Bluetooth / Both -->
- **Mode tested:** <!-- Compatibility (Xbox 360 / DS4) / Native / DSU -->
