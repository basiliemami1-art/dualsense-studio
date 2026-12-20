# Packages and publisher verification

## Scoop

```powershell
scoop install https://raw.githubusercontent.com/basiliemami1-art/dualsense-studio/main/packaging/scoop/dualsense-studio.json
```

## WinGet

[Local manifests](winget/) track the latest verified release. Microsoft reviews [the initial catalog submission](https://github.com/microsoft/winget-pkgs/pull/512419) independently. Until the package is listed, use the [GitHub installer](https://github.com/basiliemami1-art/dualsense-studio/releases/latest).

```powershell
./scripts/sync-packages.ps1 -Check
winget validate --manifest packaging/winget
```

After a successful Release, [Sync package manifests](../.github/workflows/packages.yml) verifies the GitHub asset digests against SHA256SUMS.txt and updates the Scoop and WinGet files on main. To update the external catalog after Microsoft accepts the first submission, configure the repository secret `WINGET_TOKEN` with permission to submit updates via your fork and switch `ENABLE_WINGET` to `true`. Keep the switch off while the initial submission is under review.

## Authenticode

The current packages are unsigned. Starting with v2.1.3, GitHub build attestations identify the build workflow. Check the [release notes](https://github.com/basiliemami1-art/dualsense-studio/releases/latest) for each release.

The [Release job](../.github/workflows/release.yml) supports an authorized password-protected PFX on its Windows runner. Set `SIGN_PFX_BASE64` and `SIGN_PFX_PASSWORD` in Actions secrets. Never commit a key. Set the repository variable `REQUIRE_SIGNING=true` to block release if either secret is absent. Hardware-backed or cloud-only certificates require the respective provider's integration.

Velopack requests SHA-256 signing and timestamping. Before publication, [verify-signatures.ps1](../scripts/verify-signatures.ps1) checks Setup and the application inside the portable ZIP. Both must have valid timestamped signatures from the same signer when signing is configured. Partial configuration, mixed signers and invalid signatures stop the workflow. Run the same gate locally after packaging with:

```powershell
./scripts/verify-signatures.ps1 -Directory artifacts/releases -RequireSigned
```

Recheck the public verification text after the first signed release. SmartScreen reputation is separate from signature verification.
