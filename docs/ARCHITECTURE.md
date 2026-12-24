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
    Game -->|"Sound, only while smart haptics is on"| Sense[SoundSense]
    Sense --> Smart[SmartHaptics]
    Game -->|Moment of its rumble| Smart
    Engine -->|Fire button and bow draw| Smart
    Forza["Forza Data Out, optional"] -->|UDP on 127.0.0.1| Smart
    Rim["Red picture edge, optional"] --> Smart
    Smart -->|SmartVoice| Audio
    Smart -->|Trigger feel| Pad
    Audio -->|USB audio or Bluetooth 0x39| Pad
    Native[Game with native support] -->|Direct USB| Pad
    Native -->|Virtual USB| Bridge[DualSenseBridge]
    Bridge -->|Bluetooth| Pad
```

Compatibility and native handoff are alternative paths. Native USB releases the virtual output. The Bluetooth bridge needs usbip-win2 and HidHide. DSU is optional.

The 3D controller has a path of its own. `TiltView` only says what to show. `PadStudio` draws it on a separate thread: `PadRenderer` talks to Direct3D 11 directly, without a library, in strips that share one multisampled buffer, and the finished picture is copied into the window. `OnScreen` tells when nobody can see the window; then nothing is drawn. The model and the compiled shaders are built by `scripts/build-pad-model.py` and `scripts/build-pad-shaders.py`; a test fails if the shaders do not belong to their source.

- [3D controller](../src/DualSenseStudio.App/Controls/Pad/PadStudio.cs)
- [Polling and timing](../src/DualSenseStudio.App/Services/ControllerEngine.cs)
- [USB and Bluetooth output](../src/DualSenseStudio.App/Services/ControllerAudio.cs)
- [Smart haptics](SMART-HAPTICS.md)
- [Patch format](../src/DualSenseStudio.App/Models/StudioPatchFile.cs)
- [Privacy and security](../SECURITY.md)
