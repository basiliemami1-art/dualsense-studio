# Roadmap · نقشهٔ راه

[Live project board · برد توسعه](https://github.com/users/basiliemami1-art/projects/1)

## Shipped with 2.1.4

- [x] Import and export complete, validated Studio patches in both languages.
- [x] Publish four downloadable patches and [repeatable measurements](PERFORMANCE.md).
- [x] Check packaged signatures before publication and sync release manifests against checksums.

## In verification

- [ ] Try smart haptics in real games of each kind and with the controller in hand; so far it is measured with made-up sounds. [What was measured](SMART-HAPTICS.md)
- [ ] Add more games with official data to smart haptics; only Forza Data Out is read today.
- [ ] Track [WinGet submission #512419](https://github.com/microsoft/winget-pkgs/pull/512419) through Microsoft validation. [Packaging](../packaging/README.md)
- [x] Cut idle allocation by 84 % and private memory by 8 MiB in English; return GC space after the 3D view ([2.1.5 measurements](PERFORMANCE.md)).
- [ ] Repeat memory measurements with a controller connected and on another PC; keep the working set below 150 MiB without interrupting playback.
- [ ] Add dated USB and Bluetooth reports to the [game matrix](GAMES.md).

## Needs external equipment or enrollment

- [ ] Measure end-to-end response with an external sensor and run a battery comparison.
- [ ] Enable mandatory signing after enrolling a trusted Windows publisher certificate.

[Discussion and evidence](https://github.com/basiliemami1-art/dualsense-studio/discussions) · [Track issues](https://github.com/basiliemami1-art/dualsense-studio/issues)
