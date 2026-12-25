# Performance and device checks

## After 2.3.0 · 3D view that adapts, before and after

**25 December 2026** · five valid runs of 2.3.0 and five of the present source with the same `./scripts/benchmark.ps1`, some of them in turn. Windows 11 Pro build 26300, 24 logical processors, screen 3840 × 2160 at 120 Hz and 300 %, window 1200 × 733, on mains power, 2 to 3 % other load before each run. The picture is drawn by the Intel UHD Graphics of this PC, whose memory counts as the app's own. No controller. The app's one-time request for a smaller working set is left out, which is why these numbers are higher than the older ones below. Medians of the runs, before → **after**.

| View | Pictures/s | Drawing one, ms | Gap P95 / P99, ms | Late | Buffers made | CPU |
|---|---:|---:|---:|---:|---:|---:|
| 3D, in the background | 30.3 → **30.0** | 17.6 → **17.6** | 33.8 / 34.5 → **34.3 / 35.4** | 0.0 → **0.0** % | 0 → **0** | 0.74 → **0.69** % |
| 3D, in front | 41.3 → **59.8** | 17.5 → **12.1** | 25.0 / 26.0 → **17.3 / 17.9** | 4.5 → **0.0** % | 0 → **0** | 0.83 → **1.00** % |
| 3D, in front, screen at 100 % | 62.0 → **60.0** | 5.0 → **6.3** | 16.7 / 17.1 → **17.3 / 17.8** | 0.0 → **0.0** % | 0 → **0** | 0.82 → **0.89** % |
| 3D, while the window is resized | 37.3 → **58.8** | 18.0 → **12.0** | 31.6 / 40.2 → **21.3 / 25.2** | 59.1 → **1.0** % | 138 → **27** | 3.72 → **3.25** % |

| View | Private MiB, mean / peak | Working set MiB, mean / peak | Private under 150 MB | Private under 150 MiB |
|---|---:|---:|---:|---:|
| Controls, idle | 67 / 67 → **64 / 66** | 166 / 166 → **162 / 164** | 100 → **100** % | 100 → **100** % |
| 3D, in the background | 151 / 153 → **149 / 151** | 263 / 266 → **261 / 263** | 0 → **9** % | 21 → **60** % |
| 3D, in front | 157 / 163 → **141 / 147** | 274 / 280 → **258 / 265** | 0 → **84** % | 0 → **100** % |
| 3D, in front, screen at 100 % | 152 / 156 → **136 / 139** | 270 / 274 → **253 / 257** | 12 → **100** % | 12 → **100** % |
| 3D, while the window is resized | 150 / 165 → **132 / 154** | 269 / 283 → **251 / 272** | 18 → **99** % | 52 → **99** % |
| 3D, covered | 103 / 140 → **93 / 123** | 222 / 262 → **211 / 244** | 100 → **100** % | 100 → **100** % |
| 3D, minimised | 98 / 137 → **83 / 114** | 216 / 259 → **202 / 235** | 100 → **100** % | 100 → **100** % |
| 3D, ten seconds after the last change | 77 / 94 → **69 / 89** | 196 / 213 → **187 / 207** | 100 → **100** % | 100 → **100** % |

- **In front, 60 pictures a second instead of 41.** This chip needs 17.5 ms for 1.2 million pixels, more than the 16.7 ms there are. The automatic quality now draws 0.7 million there, so the picture is a little softer in exchange, and the CPU does slightly more, because it shows half as many pictures again. A window that has not been in front yet still draws 1.2 million.
- A picture counts as late when it comes after more than 25 ms in front, 50 ms in the background.
- **150 MB (150,000,000 bytes), private:** kept at all times in Controls, covered, minimised and at rest, before and after. In front it is now kept 84 % of the time, before never. Against 150 MiB (157,286,400 bytes) it is kept all the time in the middle run, and 92.5 % in the worst one.
- **150 MB, working set:** still kept in none of these views, before or after.
- **The start is as quick as before:** 741 and 756 ms from the entry point to the first picture, medians of five starts in turn. The benchmark's own `startupMs` cannot be compared here: a copy that was just built takes some 0.6 s longer from the drive the new source lies on, and the old version does so too.
- Runs were left out when the window was not in front, or was touched while it was measured: three of 2.3.0 and one of the low quality.

One run each of the other choices, in front:

| Choice | Pictures/s | Million pixels | Drawing one, ms | CPU | Private MiB, mean / peak | Working set MiB, mean / peak |
|---|---:|---:|---:|---:|---:|---:|
| Low power | 30.1 | 0.42 | 9.1 | 0.81 % | 139 / 146 | 258 / 265 |
| High | 29.6 | 1.93 | 24.9 | 0.80 % | 186 / 194 | 303 / 311 |

High is meant for a faster chip: this one draws it only 30 times a second. Low power is limited to 30 on purpose.

**With Memory saver on**, one run, not to be mixed with the tables above: working set 120 MiB in Controls, 244 in front and 81 ten seconds after the last change; private 47, 144 and 38. So the working set stays under 150 MB in Controls and at rest, and not while the 3D view moves.

## Coming and going a thousand times

**25 December 2026** · 1,000 simulated rounds in 31 minutes: connect, play, stop, pull the plug with a button held and the motors on, plug in again. Every fifth round another game takes the controller and gives it back; every tenth round the engine is closed and opened. The controller, the games and the pad they see are simulated.

| Middle value of 25 samples | Rounds 260 to 500 | Rounds 760 to 1,000 |
|---|---:|---:|
| Managed memory, MB | 8.36 | 8.36 |
| Private memory, MB | 34.6 | 31.9 |
| Working set, MB | 100.0 | 97.6 |
| Threads | 19 | 19 |
| Open handles, all | 644 | 788 |
| Open handles without SDL's own | 530 | 524 |

- No button stayed pressed, no trigger stayed tight and no virtual pad stayed behind in any round.
- The first try was not clean: managed memory grew from 26 to 50 MB, because a closed engine was still held by its game library. That is fixed, and a test holds it.
- **The handles that remain are SDL's.** SDL 3.4.20 makes one Windows event each time its joystick part starts and never closes it. The same happens with SDL alone, without any code of this app. In the app that is one handle at the start and one after each game that wants the controller to itself; a few bytes of the system's memory each, given back when the app closes.
- From a simulated press to the simulated game at 500 Hz: P50 1.10 ms, P95 2.13 ms, P99 2.51 ms. **This is the way inside the program, not the delay of a real controller**, which needs a sensor or a high-speed camera.
- Not done: 24 hours on real hardware, and Windows going to sleep and waking up.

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
