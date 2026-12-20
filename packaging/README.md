# Packaging & Open-Source Code Signing

## 1. Scoop (works immediately)

Users can install the portable release directly via Scoop today:

```powershell
scoop install https://raw.githubusercontent.com/basiliemami1-art/dualsense-studio/main/packaging/scoop/dualsense-studio.json
```

## 2. Windows Package Manager (Winget)

Schema-validated `1.9.0` multi-file manifests for `basiliemami1-art.DualSenseStudio` live in [`packaging/winget/`](winget/).

### Initial submission to `microsoft/winget-pkgs`

1. Validate locally (optional): `winget validate --manifest packaging\winget`
2. Submit the initial package with [`wingetcreate`](https://github.com/microsoft/winget-create):
   ```powershell
   winget install Microsoft.WingetCreate
   wingetcreate submit packaging\winget --token <YOUR_CLASSIC_PAT_WITH_PUBLIC_REPO>
   ```
3. Once the first PR is merged into `microsoft/winget-pkgs`, enable automated release updates in this repository:
   - Add `WINGET_TOKEN` (a GitHub PAT with `public_repo` scope on a fork of `microsoft/winget-pkgs`) under **Settings › Secrets and variables › Actions › Secrets**.
   - Add repository variable `ENABLE_WINGET` = `true` under **Variables**.
   - Every future `v*` tag pushed to [`.github/workflows/release.yml`](../.github/workflows/release.yml) will automatically publish to Winget.

## 3. Free Open-Source Code Signing (SignPath Foundation)

DualSense Studio meets all SignPath Foundation OSS requirements (MIT license, public GitHub Actions builds from tagged source, no bundled third-party binaries or drivers in source control, [`CODE_OF_CONDUCT.md`](../CODE_OF_CONDUCT.md) and [`SECURITY.md`](../SECURITY.md)).

To eliminate Windows SmartScreen warnings:

1. Apply for an Open Source project certificate at <https://about.signpath.io/product/open-source>.
2. Point SignPath to the `Release` workflow ([`.github/workflows/release.yml`](../.github/workflows/release.yml)), or supply a code-signing certificate via the pre-wired `SIGN_PFX_BASE64` and `SIGN_PFX_PASSWORD` repository secrets.
