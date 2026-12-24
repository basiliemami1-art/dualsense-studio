# Performance and device checks

## 2.3.0 · new 3D controller

**24 December 2026** · same PC (screen at 300 %), no controller connected, one run of `./scripts/benchmark.ps1`. 2.2.0 values in brackets. The picture is drawn on the Intel graphics of this PC, whose memory counts as the app's own.

| View | Working set mean MiB | Private MiB | Allocated KiB/s | CPU |
|---|---:|---:|---:|---:|
| Controls, idle | 123 (115.6) | 47.9 (48.1) | 157 (165) | 0.34% (0.26%) |
| Moving 3D test input, 30 pictures/s | 235 (194.9) | 141 (108.6) | 679 (939) | 0.62% (1.30%) |
| Studio, after the test input | 121 (110.5) | 81 (56.9) | 228 (198) | 0.16% (0.29%) |

- The benchmark's window is in the background, where 30 pictures a second are drawn. In front it is 54 to 55, at 0.5 to 0.9 % CPU. Single runs differ by about 0.15 points and 8 MiB.
- Moving costs 32 MiB more than before: about 37 bytes for each of up to 1.2 million pixels, and the graphics driver's own share. Ten seconds after the last change the graphics device is released and private memory falls to about 80 MiB in a window that has just been busy.
- Covered by another window or minimised: 0 pictures, 0.13 to 0.23 % CPU.
- A covered window rightly draws nothing, so the benchmark keeps its own on top and records the pictures per second it saw.

## 2.2.0 · new graphics

**22 December 2026** · same PC, no controller connected, one run of `./scripts/benchmark.ps1`. 2.1.5 values in brackets.

| View | Working set mean / peak MiB | Private MiB | Allocated KiB/s | CPU |
|---|---:|---:|---:|---:|
| Controls, idle | 115.6 / 119.7 (116.5) | 48.1 (44.1) | 165 | 0.26% (0.35%) |
| Moving 3D test input | 194.9 / 200.6 (154.0) | 108.6 (67.3) | 939 | 1.30% (0.94%) |
| Studio, after the test input | 110.5 / 121.3 (113.4) | 56.9 (50.5) | 198 | 0.29% (0.27%) |

Idle use is about the same. While inputs move in the 3D view, reflections and glows take about 40 MiB and 0.35 points of CPU more; the 2D view and hidden windows do not pay for them.

## 2.1.5 · memory and allocation work

**20 December 2026** · same PC, no controller connected, so the input loop idles at 30 Hz. Three runs of `./scripts/benchmark.ps1`, averaged; [raw runs](../tests/benchmark-2.1.5-no-controller.json). "Before" is one run of the same build without these changes.

| View | Working set mean / peak MiB | Private MiB | GC committed MiB | Allocated KiB/s | CPU |
|---|---:|---:|---:|---:|---:|
| Controls, idle | 116.5 / 129.5 (before 132.8) | 44.1 (52.0) | 6.8 (7.1) | 133 (812) | 0.35% |
| Moving 3D test input | 154.0 / 166.9 (158.5) | 67.3 (70.9) | 23.6 (23.8) | 1,069 (2,394) | 0.94% |
| Studio, after the test input | 113.4 / 125.8 (160.1) | 50.5 (67.8) | 8.6 (24.2) | 243 (1,028) | 0.27% |

- **Working set** counts every resident page, including WPF, .NET and graphics-driver code shared with other processes. **Private** is what Task Manager's Memory column shows.
- In English, status lines were set in Persian and then replaced by the translation watcher, and the translator turned every plain text block into a text tree, so each update inserted a new Run. Text is now translated before it is set, skipped when unchanged, and plain blocks stay plain.
- After the 3D model is first shown, the GC's spare allocation space is returned once the app is calm: no game, no test display and the controller at rest. It never runs during play.
- Still open: the same run with a controller on Bluetooth at 120 Hz. The 2.1.4 numbers below were taken that way and are not directly comparable with this table.

## 2.1.4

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
- Repeat the 2.1.5 run with a controller on Bluetooth and the virtual pad connected, then track working set during gameplay against the 150 MiB target. Without a controller, idle and Studio now stay below it; moving 3D input does not.

<div dir="rtl">

### نتیجهٔ آزمون

دستهٔ Edge با بلوتوث متصل بود. ورودی متحرک نمای سه‌بعدی شبیه‌سازی شد. مقادیر حافظه مربوط به فرایند آزمایش با پنجرهٔ WPF هستند. هر سه حالت بالای ۱۵۰ مِبی‌بایت بودند. زمان ۰٫۶۴ میلی‌ثانیه مربوط به نوشتن بسته روی رایانه است. اندازه‌گیری تأخیر تا حس لرزش، مصرف باتری، اتصال USB و عملکرد داخل بازی به آزمون جداگانه نیاز دارد.


نسخهٔ ۲٫۱٫۵ (بدون دسته): در حالت انگلیسی، متن‌های وضعیت هر بار اول فارسی و بعد انگلیسی نوشته می‌شدند و هر به‌روزرسانی یک Run تازه می‌ساخت. این رفع شد: تخصیص حافظه در حالت بیکار از ۸۱۲ به ۱۳۳ کیلوبایت در ثانیه رسید و حافظهٔ خصوصی از ۵۲ به ۴۴ مِبی‌بایت. پس از نمای سه‌بعدی، فضای اضافهٔ GC فقط وقتی برنامه آرام است آزاد می‌شود.

</div>
