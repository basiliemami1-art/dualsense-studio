# Security Policy

## Supported Versions

Security fixes are released on the latest minor release line and delivered automatically through the built-in Velopack update feed (GitHub Releases).

| Version | Supported |
| --- | :---: |
| Latest minor release (`2.2.x` now) | Yes |
| Older | No |

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues or discussions.

Instead, use **[GitHub Private Vulnerability Reporting](https://github.com/basiliemami1-art/dualsense-studio/security/advisories/new)** on this repository:

1. Open the [Security Advisories submission form](https://github.com/basiliemami1-art/dualsense-studio/security/advisories/new).
2. Include affected version(s), Windows build, steps or proof-of-concept to reproduce, and impact.
3. You can write in **English** or **Persian (فارسی)**.

We aim to acknowledge reports within **72 hours**, confirm reproduction and severity within **7 days**, and coordinate disclosure once a patched release is available.

## Security Architecture & Scope

DualSense Studio runs per-user (`%LocalAppData%\DualSenseStudio`, configuration in `%AppData%\DualSenseStudio`) without requiring administrator privileges during normal operation. Reports involving any of the following boundaries are especially welcome:

- **Local network surfaces:**
  - **DSU (cemuhook) motion server:** binds strictly to loopback (`127.0.0.1:26760`, UDP) when enabled. Any unintended non-loopback exposure, packet parsing memory/CPU exhaustion, or out-of-bounds read is in scope.
  - **USB/IP virtual DualSense bridge:** interacts locally with `usbip-win2` over loopback when Bluetooth native mode is enabled.
- **Privilege elevation boundary (`HidHideCLI.exe`):**
  - DualSense Studio installs **no kernel drivers** of its own. Its only optional UAC elevation invokes an already-installed `HidHideCLI.exe` discovered from `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`. Path validation, argument quoting, or untrusted binary execution issues are in scope.
- **Update & supply-chain integrity:**
  - Automatic updates use Velopack against `https://github.com/basiliemami1-art/dualsense-studio` (or a user-configured `UpdateSource`). Releases are built reproducibly on GitHub-hosted runners from tagged commits by [`.github/workflows/release.yml`](.github/workflows/release.yml) and published with `SHA256SUMS.txt` and cryptographic SLSA build provenance attestations (`actions/attest-build-provenance`, verifiable via `gh attestation verify`).
  - Automated static security analysis runs on every push and weekly via **GitHub CodeQL** (`.github/workflows/codeql.yml`), and dependencies are monitored weekly by **Dependabot** (`.github/dependabot.yml`).
- **Audio & privacy isolation:**
  - Optional smart haptics (off by default) uses the same in-memory loopback of the foreground game; nothing of it is stored. Its two helpers are separate opt-ins: one reads 48 × 27 points of the game window four times a second and keeps no picture; the other receives Forza Data Out on `127.0.0.1` (UDP). Shared `.dshaptic` files are size-limited, strictly parsed JSON and cannot turn either helper on.
  - Optional game-audio haptic texture uses Windows per-process WASAPI loopback on the foreground game PID in memory only and never writes audio to disk or transmits telemetry.

## Out of Scope

- Vulnerabilities inside upstream optional prerequisites (`ViGEmBus`, `usbip-win2`, `HidHide`) themselves — please report those directly to their respective upstream maintainers, though hardening suggestions on how DualSense Studio interacts with them are welcome.
- Windows SmartScreen warnings caused by unsigned binaries (documented in [`README.md`](README.md#verifying-the-download) until open-source code signing is active).
