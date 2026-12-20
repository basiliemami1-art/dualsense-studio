# Controller and haptic paths

```mermaid
flowchart TD
    Pad["DualSense or Edge"] -->|USB or Bluetooth| SDL[SDL3]
    SDL --> Engine[ControllerEngine]
    Engine --> UI[WPF preview and diagnostics]
    Engine --> Aim[Gyro and input processing]
    Aim --> Virtual["ViGEmBus virtual Xbox / DS4"]
    Virtual --> Game[Game]
    Engine --> DSU[DSU loopback]
    DSU --> Emulator[Emulator]
    Game -->|Standard rumble| Mixer[RumbleMixer]
    Mixer --> Audio[ControllerAudio]
    Studio[Haptic Studio patch] --> Audio
    Audio -->|USB audio or Bluetooth 0x39| Pad
    Native[Game with native support] -->|Direct USB| Pad
    Native -->|Virtual USB| Bridge[DualSenseBridge]
    Bridge -->|Bluetooth| Pad
```

Compatibility and native handoff are alternative paths. Native USB releases the virtual output. The Bluetooth bridge needs usbip-win2 and HidHide. DSU is optional.

- [Polling and timing](../src/DualSenseStudio.App/Services/ControllerEngine.cs)
- [USB and Bluetooth output](../src/DualSenseStudio.App/Services/ControllerAudio.cs)
- [Patch format](../src/DualSenseStudio.App/Models/StudioPatchFile.cs)
- [Privacy and security](../SECURITY.md)
