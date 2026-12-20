# Performance and device checks

**2.1.4 · 20 December 2026** · Windows 11 Pro build 26300, Core i7-14650HX, 32 GB RAM. DualSense Edge over Bluetooth with virtual output connected. One local Release build at 120 Hz. [Raw measurements](../tests/benchmark-2.1.4.json).

| View | Mean / peak MiB | CPU | Loop Hz |
|---|---:|---:|---:|
| Controls, idle | 173.2 / 177.2 | 0.82% | 120.07 |
| Moving 3D test input | 190.2 / 191.5 | 0.88% | 120.04 |
| Studio, 3D visible | 189.7 / 196.7 | 0.39% | 120.02 |

| Engine processing (ms) | P50 | P95 | P99 |
|---|---:|---:|---:|
| Controls | 0.051 | 0.156 | 0.163 |
| 3D preview | 0.045 | 0.134 | 0.156 |
| Studio | 0.047 | 0.113 | 0.157 |

The WPF harness timed 1.60 seconds from its entry point to first content render, before starting the controller engine. This excludes process launch, updates and first-run migration. Each phase settles for 4 seconds and takes 50 working-set samples about 200 ms apart. CPU is process time divided by elapsed time and logical processors. The percentile columns are the engine's last reporting window per phase. They measure processing inside the loop. End-to-end input and physical actuator latency still need external measurement.

**Hardware checks** — XInput feedback and stop, short adaptive trigger preset and release, handoff and reconnect, gyro and accelerometer passed. The Bluetooth probe sent 60 of 60 HID writes successfully at 46.6 packets/s. Mean host write time was 0.64 ms, maximum 0.82 ms. The engine test streamed at 47.2 packets/s with zero reported write errors and returned to silence. The gyro probe saw 68 distinct readings and 9.84 m/s² mean gravity magnitude.

**Synthetic checks** — 1,000 simulated USB/IP reconnects and 24 simulated hours of 48 kHz packet timing. This does not establish 24 hours of continuous physical operation.

## Reproduce on Windows

Close Studio first. The benchmark opens a test window with isolated settings and no automatic game handoff. Hardware probes can vibrate the pad, change triggers momentarily and reconnect the virtual device. Run them outside a game.

```powershell
./scripts/benchmark.ps1
$env:STUDIO_STRESS='1'
dotnet run -c Release --project tests/DualSenseStudio.Tests -- --ci
Remove-Item Env:STUDIO_STRESS
dotnet run -c Release --project tests/DualSenseStudio.Tests -- --gyro
dotnet run -c Release --project tests/DualSenseStudio.Tests -- --hardware
dotnet run -c Release --project tests/DualSenseStudio.Tests -- --bt-haptics
```

## Still to measure

- Run three starts after reboot and three warm launches, recording time to usable input.
- Compare USB against Bluetooth with the same firmware, game build and repeated input. Use an external high-speed recording or sensor for physical timing.
- Compare one hour of the same game scene with effects disabled and enabled, fixed lighting and initial charge. Record reconnects and battery change.
- Track working set during gameplay and investigate the 150 MiB target. Every mean above exceeded it.

<div dir="rtl">

### نتیجهٔ آزمون

دستهٔ Edge با بلوتوث متصل بود. ورودی متحرک نمای سه‌بعدی شبیه‌سازی شد. مقادیر حافظه مربوط به فرایند آزمایش با پنجرهٔ WPF هستند. هر سه حالت بالای ۱۵۰ مِبی‌بایت بودند. زمان ۰٫۶۴ میلی‌ثانیه مربوط به نوشتن بسته روی رایانه است. اندازه‌گیری تأخیر تا حس لرزش، مصرف باتری، اتصال USB و عملکرد داخل بازی به آزمون جداگانه نیاز دارد.

</div>
