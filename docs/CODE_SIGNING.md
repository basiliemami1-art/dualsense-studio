# Code signing policy

**Status:** DualSense Studio is applying to the [SignPath Foundation](https://signpath.org) open-source program. Once the application is accepted, release builds will carry the line below and an Authenticode signature. Until then, releases are unsigned; check them with the SHA-256 checksums and GitHub build attestations described in each release's notes.

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## What is signed

- Only `DualSenseStudio.exe`, the Velopack `Setup.exe` and the packages built from a tagged commit of this repository by the public [Release workflow](https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/release.yml) on GitHub-hosted runners.
- Nothing built on a personal computer is submitted for signing.
- Third-party files keep their own publishers' signatures, or ship unsigned, and are never signed with this project's certificate: SDL3 (`SDL3.dll`), the ViGEm client and Velopack runtime libraries. Licences are listed in [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).
- Every signing request is approved by hand for each release.

## Team roles

DualSense Studio has one maintainer.

| Role | Members |
|---|---|
| Committers and reviewers | [basiliemami1-art](https://github.com/basiliemami1-art) |
| Approvers | [basiliemami1-art](https://github.com/basiliemami1-art) |

Pull requests from anyone else are reviewed by the maintainer before they are merged. Multi-factor authentication is required on GitHub and SignPath for every role.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it, with one automatic exception: it checks this repository's GitHub Releases for a newer version. That request sends no personal data and can be turned off on the **Status** tab with **Check automatically when the app starts**. Settings stay in `%AppData%\DualSenseStudio`. There is no telemetry. The DSU motion server listens on `127.0.0.1` only.

The app changes system settings only after a visible action: HidHide's hide list and allow list, after a Windows administrator prompt, and the default sound devices, which are restored when the controller claimed them. It installs no drivers. Uninstall it from **Windows Settings → Apps**; the portable copy is removed by deleting its folder.

## Reporting

Report a signed file that breaks this policy to the maintainer through a [private security advisory](https://github.com/basiliemami1-art/dualsense-studio/security/advisories/new), or to SignPath at support@signpath.io.

## Wiring the signing step after approval

Velopack packs the signed executable into the installer, so signing happens in two rounds inside `release.yml`:

1. Build and publish `DualSenseStudio.exe`, upload it as a workflow artifact and submit it with [`signpath/github-action-submit-signing-request`](https://github.com/signpath/github-action-submit-signing-request) (`wait-for-completion: true`), then put the signed file back in the publish folder.
2. Run `vpk pack` without `--signParams`, submit `DualSenseStudio-win-Setup.exe` the same way, and let `scripts/verify-signatures.ps1 -RequireSigned` stop the release if either signature is missing.

The SignPath organization ID, project slug and signing-policy slug go into repository variables, and the API token into the `SIGNPATH_API_TOKEN` secret. The SignPath artifact configuration must require product name `DualSense Studio` and the release's product version on every signed file.
