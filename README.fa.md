<div dir="rtl">

<p align="center">
  <img src="src/DualSenseStudio.App/Assets/dualsense-pulse-app.png" width="96" height="96" alt="آیکون DualSense Studio">
</p>

<h1 align="center">DualSense Studio</h1>

<p align="center">
  هپتیک HD، تریگرهای تطبیقی و ژیروسکوپ دستهٔ PS5 DualSense و DualSense Edge برای ویندوز — روی USB و بلوتوث.
</p>

<p align="center" dir="ltr">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/basiliemami1-art/dualsense-studio?color=53E6B6&label=release"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/codeql.yml/badge.svg"></a>
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/basiliemami1-art/dualsense-studio/total?color=7FD8FF"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-blue"></a>
  <img alt="Windows 10/11 x64" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4">
</p>

<p align="center">
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Setup.exe"><b>دانلود نصب‌کننده</b></a> ·
  <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip">نسخهٔ قابل حمل (Portable)</a> ·
  <a href="https://basiliemami1-art.github.io/dualsense-studio/">وب‌سایت</a> ·
  <a href="https://github.com/basiliemami1-art/dualsense-studio/discussions">پرسش‌وپاسخ (Discussions)</a> ·
  <a href="CHANGELOG.md">تاریخچهٔ تغییرات</a> ·
  <a href="README.md">English</a>
  <br><sub>نصب‌کننده <b>امضای دیجیتال ندارد</b> و <b>هیچ درایوری نصب نمی‌کند</b> · چک‌سام‌های SHA-256 در <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/latest">صفحهٔ انتشار</a> · <a href="#بررسی-اصالت-فایل-دانلودشده">روش بررسی فایل</a></sub>
</p>

نرم‌افزار رایگان و متن‌باز ویندوز برای کنترلرهای **PlayStation 5 DualSense** و **DualSense Edge**: تبدیل لرزش معمولی بازی‌ها به هپتیک صوتی (Voice-coil HD) روی بلوتوث و USB، طراحی موج در **استودیوی هپتیک**، تریگرهای تطبیقی، نشانه‌گیری با ژیروسکوپ، سرور حرکتی DSU برای شبیه‌سازها، پروفایل‌ها و دکمه‌های پشتی Edge، و **حالت بومی (Native)** برای رساندن مستقیم افکت‌های اصلی بازی‌های سازگار با DualSense — هم روی USB و هم روی بلوتوث.

رابط کاربری برنامه کاملاً به **فارسی و انگلیسی** در دسترس است (تب *وضعیت* › *زبان*؛ حالت *خودکار* از زبان نمایش ویندوز پیروی می‌کند).

### دو نوع هپتیک: بازی شما کدام را دریافت می‌کند؟

| | **حالت سازگاری (Compatibility)** | **حالت بومی (Native)** |
|---|---|---|
| **بازی‌ها** | بیشتر بازی‌های PC (ساخته‌شده برای کنترلر Xbox / XInput) | بازی‌های دارای پشتیبانی داخلی از DualSense |
| **آنچه حس می‌کنید** | لرزش استاندارد بازی که توسط برنامه به هپتیک HD بازسازی می‌شود | هپتیک، صدای بلندگو و افکت تریگر اصلیِ طراحی‌شده توسط سازندهٔ بازی |
| **اتصال USB** | بله (نیازمند ViGEmBus) | بله، مستقیم (بدون نیاز به درایور) |
| **اتصال بلوتوث** | بله (نیازمند ViGEmBus) | بله، با DualSense سیمی مجازی (`usbip-win2` + `HidHide`) |

<p align="center">
  <a href="https://basiliemami1-art.github.io/dualsense-studio/#video"><img src="site/assets/promo-readme.jpg" width="820" alt="تماشای ویدیوی یک‌دقیقه‌ای DualSense Studio"></a>
  <br><sub><b><a href="https://basiliemami1-art.github.io/dualsense-studio/#video">تماشای ویدیوی معرفی یک‌دقیقه‌ای</a></b> · پیش‌نمایش سه‌بعدی، استودیوی هپتیک و حالت بومی روی بلوتوث (با زیرنویس فارسی در وب‌سایت) · <a href="https://github.com/basiliemami1-art/dualsense-studio/releases/download/v2.1.2/dualsense-studio-promo.mp4">دانلود مستقیم MP4</a></sub>
</p>

## مقایسه با ابزارهای مشابه

| قابلیت | **DualSense Studio** | **DS4Windows** | **DSX (Steam)** | **Steam Input** |
|---|---|---|---|---|
| **مجوز و قیمت** | رایگان و متن‌باز (MIT) | رایگان و متن‌باز (بایگانی‌شده) | پولی و متن‌بسته | رایگان (وابسته به کلاینت Steam) |
| **هپتیک HD روی بلوتوث از لرزش XInput** | بله (زمان‌بندی دقیق نمونه‌ای `0x39` + سبک غنی) | شبیه‌سازی موتور معمولی | DLC پولی / تبدیل صدا | لرزش استاندارد |
| **هپتیک، بلندگو و تریگر بومی بازی روی بلوتوث** | بله (پل داخلی USB مجازی با `usbip-win2`) | خیر | DLC جداگانهٔ پولی | جزئی (بدون بلندگو / وابسته به بازی) |
| **استودیوی هپتیک (ADSR، اکولایزر ۳ بانده، طیف زنده، مقایسهٔ A/B)** | داخلی و رایگان | خیر | خیر | خیر |
| **حالت‌های تریگر تطبیقی (سلاح، لرزش تریگر، ناحیهٔ جداگانهٔ L2/R2)** | داخلی | پایه | داخلی | تنظیمات Steam |
| **تله‌متری، تبلیغات یا نصب خودکار درایور هسته** | هیچ‌کدام (صفر تله‌متری، بدون نصب درایور مخفی) | نصب درایور هنگام راه‌اندازی | سرویس‌های پس‌زمینه / Steam | اجرا درون کلاینت Steam |

## تصاویر محیط برنامه

<table>
  <tr>
    <td width="50%"><img src="site/assets/screen-studio-fa.jpg" alt="استودیوی هپتیک با طیف زنده و نمای سه‌بعدی دسته"><br><sub><b>استودیوی هپتیک</b> — پوش ADSR، تنظیم مستقل چپ/راست، اکولایزر ۳ بانده، بازپخش ۶ ثانیه‌ای و نمای سه‌بعدی</sub></td>
    <td width="50%"><img src="site/assets/screen-haptics-fa.jpg" alt="تنظیمات هپتیک HD، تریگر تطبیقی و جاروب فرکانس"><br><sub><b>هپتیک و تریگرها</b> — هپتیک HD بلوتوث، جاروب ۳۰ تا ۴۰۰ هرتز و حالت تریگر سلاح</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="site/assets/screen-controls-fa.jpg" alt="پایش زندهٔ کنترل‌ها و مدیریت پروفایل‌ها"><br><sub><b>کنترل‌ها و پروفایل‌ها</b> — دستهٔ مجازی Xbox 360 / DualShock 4، نشانه‌گیری ژیرو و اسلات‌های DualSense Edge</sub></td>
    <td width="50%"><img src="site/assets/screen-accuracy-fa.jpg" alt="نمودار دقت استیک‌ها، ددزون دایره‌ای و زاویهٔ ژیروسکوپ"><br><sub><b>دقت و عیب‌یابی</b> — دایره‌ای بودن مسیر استیک، منحنی ددزون و نمایشگر سه‌بعدی زاویهٔ دسته</sub></td>
  </tr>
</table>

## امکانات کلیدی

- **حالت سازگاری برای بازی‌های XInput**: تبدیل ورودی DualSense به دستهٔ مجازی Xbox 360 یا DualShock 4 (با ViGEmBus) و بازگرداندن لرزش بازی به DualSense.
- **هپتیک صوتی HD بدون نیاز به کابل USB**: تبدیل لرزش بازی به هپتیک Voice-coil دسته روی بلوتوث (گزارش `0x39`) یا USB (کانال‌های صوتی ۳ و ۴).
  - زمان‌بندی دقیق در سطح نمونه (Sample-accurate) تا ضربه‌های کوتاه‌تر از یک بستهٔ بلوتوث هم حفظ شوند.
  - سبک *غنی (Rich)* با ضربهٔ آغازین، تغییر زیر و بمی متناسب با شدت، بافت ظریف و جاروب فرکانس ۳۰ تا ۴۰۰ هرتز.
  - **استودیوی هپتیک (Haptic Studio)**: پوش ADSR، فرکانس و بهرهٔ مستقل چپ/راست، اکولایزر ۳ بانده، سقف محدودکننده، طیف‌نمای زندهٔ FFT، مقایسهٔ A/B و ضبط و بازپخش استریوی ۶ ثانیه‌ای.
  - *بافت صدای بازی* (آزمایشی): ترکیب صدای بمِ فقط همان بازیِ در حال اجرا (WASAPI per-process loopback در ویندوز ۱۰ نسخهٔ ۲۰۰۴ به بعد — هرگز موسیقی یا مرورگر) صرفاً در لحظاتی که خود بازی فرمان لرزش می‌دهد.
- **تریگرهای تطبیقی** در حالت سازگاری: حالت‌های آمادهٔ مقاومت، ناحیهٔ سفارشی جدا برای L2 و R2 در هر پروفایل، حالت *سلاح (Weapon)* با حس خلاص شدن ماشه، و *لرزش تریگر* هماهنگ با بازی.
- **حالت بومی (Native)**: واگذاری مستقیم هپتیک، تریگر تطبیقی، نوار نور و بلندگو به خود بازی — روی USB به‌صورت مستقیم، و روی بلوتوث از طریق ساخت یک DualSense سیمی مجازی (`usbip-win2` + `HidHide`) با شناسایی خودکار بازی‌ها و امکان انتخاب کاور برای هر بازی.
- **نشانه‌گیری با ژیروسکوپ** (تبدیل ژیرو به استیک راست با کالیبراسیون) و **سرور حرکتی DSU** (پروتکل cemuhook روی `127.0.0.1:26760`) برای شبیه‌سازهایی مانند Cemu، Dolphin و شبیه‌سازهای Switch.
- پشتیبانی کامل از **DualSense Edge** (دکمه‌های پشتی و تغییر ۴ پروفایل با `Fn + D-pad`) و پشتیبانی از دستهٔ دوم (بازیکن ۲ با کنترلر مجازی و لرزش مستقل).
- هشدار باتری، خاموشی خودکار بلوتوث در بیکاری، چراغ بی‌صدا کردن میکروفون به سبک PS5، کوچک شدن در System Tray و بازیابی خودکار موتور ورودی پس از خطا.

## نصب و راه‌اندازی

### روش اول — نصب‌کنندهٔ کاربری (پیشنهادی)

فایل [`DualSenseStudio-win-Setup.exe`](https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Setup.exe) را از [آخرین انتشار](https://github.com/basiliemami1-art/dualsense-studio/releases/latest) دریافت و اجرا کنید.
- بدون نیاز به دسترسی مدیر (Admin) در مسیر `%LocalAppData%\DualSenseStudio` نصب می‌شود و از بخش **Settings › Apps** ویندوز قابل حذف است.
- به‌روزرسانی‌های کم‌حجم (Delta) به‌طور خودکار از GitHub Releases همین مخزن دریافت می‌شوند.

### روش دوم — نسخهٔ قابل حمل (Portable) یا Scoop

- **نسخهٔ قابل حمل:** فایل [`DualSenseStudio-win-Portable.zip`](https://github.com/basiliemami1-art/dualsense-studio/releases/latest/download/DualSenseStudio-win-Portable.zip) را در هر پوشه‌ای باز و اجرا کنید.
- **نصب با Scoop:**

<div dir="ltr">

```powershell
scoop install https://raw.githubusercontent.com/basiliemami1-art/dualsense-studio/main/packaging/scoop/dualsense-studio.json
```

</div>

- **Winget:** مانیفست‌های رسمی بستهٔ `basiliemami1-art.DualSenseStudio` در پوشهٔ [`packaging/winget/`](packaging/winget/) قرار دارند.

### پیش‌نیازهای اختیاری درایور

برنامه **هیچ درایوری همراه خود ندارد و درایوری نصب نمی‌کند**. تب *وضعیت* وضعیت نصب بودن پیش‌نیازهای اختیاری را نشان می‌دهد و به صفحهٔ رسمی هرکدام لینک می‌دهد:
- [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) — دستهٔ مجازی Xbox 360 / DualShock 4 برای حالت سازگاری
- [usbip-win2](https://github.com/vadimgrn/usbip-win2/releases) — ساخت DualSense سیمی مجازی برای هپتیک و بلندگوی بومی روی بلوتوث
- [HidHide](https://github.com/nefarius/HidHide/releases) — پنهان کردن دستهٔ بلوتوث از بازی‌ها هنگام فعال بودن پل بومی

### بررسی اصالت فایل دانلودشده

نصب‌کننده در حال حاضر **امضای دیجیتال ندارد** (نقشهٔ راه امضای رایگان متن‌باز در [`packaging/README.md`](packaging/README.md) مستند شده است). پیش از اجرا می‌توانید چک‌سام SHA-256 فایل دانلودشده را با مقدار مندرج در `SHA256SUMS.txt` در [صفحهٔ انتشار](https://github.com/basiliemami1-art/dualsense-studio/releases/latest) مقایسه کنید:

<div dir="ltr">

```powershell
Get-FileHash .\DualSenseStudio-win-Setup.exe -Algorithm SHA256
gh attestation verify .\DualSenseStudio-win-Setup.exe -R basiliemami1-art/dualsense-studio
```

</div>

تمامی نسخه‌ها به‌صورت شفاف از روی سورس تگ‌خورده توسط [ورک‌فلوی عمومی Release](https://github.com/basiliemami1-art/dualsense-studio/actions/workflows/release.yml) ساخته می‌شوند و دارای گواهی رمزنگاری‌شدهٔ اصالت ساخت SLSA ([GitHub Artifact Attestations](https://github.com/basiliemami1-art/dualsense-studio/attestations)) هستند. در صورت نمایش هشدار ویندوز SmartScreen، گزینهٔ **More info › Run anyway** را بزنید (یا از نسخهٔ قابل حمل استفاده کنید).

## کدام حالت برای بازی شما مناسب است؟

| نوع بازی | تنظیم پیشنهادی |
|---|---|
| بازی‌های XInput (ساخته‌شده برای دستهٔ Xbox) | حالت سازگاری (هپتیک بومی **خاموش**)، هپتیک HD **روشن** |
| بازی‌هایی که نماد دکمه‌های PlayStation نشان می‌دهند | حالت سازگاری با انتخاب *دستهٔ مجازی: DualShock 4* |
| بازی‌های دارای پشتیبانی بومی DualSense | حالت بومی — روی USB مستقیم، یا روی بلوتوث همراه با `usbip-win2` و `HidHide` |
| شبیه‌سازهای دارای کنترل حرکتی (Cemu، Dolphin و غیره) | روشن کردن سرور DSU و افزودن آدرس `127.0.0.1:26760` در شبیه‌ساز |

در استیم، گزینهٔ **Steam Input** را برای بازی‌هایی که با DualSense Studio اجرا می‌کنید خاموش کنید.

### جدول قابلیت‌ها بر اساس نوع بازی و اتصال

| بازی | اتصال | هپتیک | تریگر تطبیقی | پیش‌نیاز |
|---|---|---|---|---|
| بازی سازگار با Xbox (حالت سازگاری) | USB یا بلوتوث | هپتیک HD بازسازی‌شده از لرزش بازی | حالت‌های برنامه (مقاومت، سلاح، لرزش تریگر) | ViGEmBus |
| بازی سازگار با DualSense (حالت بومی) | USB | هپتیک اصلی خود بازی | تریگر، چراغ و بلندگوی خود بازی | بدون پیش‌نیاز |
| بازی سازگار با DualSense (حالت بومی) | بلوتوث | هپتیک اصلی بازی از راه DualSense مجازی USB | تریگر، چراغ و بلندگوی خود بازی | usbip-win2 + HidHide |
| بازی DualSense بدون usbip-win2 | بلوتوث | استفاده از حالت سازگاری برای هپتیک HD از لرزش | حالت‌های برنامه | ViGEmBus |

## راهنمای رابط کاربری نسخهٔ ۲٫۱

- **نمای سه‌بعدی دسته**: گزینهٔ **3D** (و برای بزرگ‌نمایی **نمای بزرگ**) را انتخاب کنید. با کشیدن ماوس یا کلیدهای جهت بچرخانید، با چرخ ماوس بزرگ‌نمایی کنید، با کلید `End` پشت دسته را ببینید و با `Home` یا دوبار کلیک نما را بازنشانی کنید.
- **جست‌وجو و بهره‌وری**: با دکمهٔ منو نوار کناری را جمع کنید، از نوار عنوان وارد حالت پایشگر فشرده شوید، با `Ctrl+F` هر تنظیمی را جست‌وجو کنید و با `Ctrl+Z` / `Ctrl+Y` تغییرات را بازگردانید.
- **کاور بازی‌ها**: در تب **بازی‌ها** روی حروف اول کارت کلیک کنید تا تصویر PNG یا JPEG دلخواه انتخاب شود (کلیک راست برای حذف کاور).
- **وضعیت و صرفه‌جویی در حافظه**: تب *وضعیت* مصرف پردازنده، نرخ حلقهٔ ورودی و زمان پردازش (P50/P95/P99) را رسم می‌کند. گزینهٔ *صرفه‌جویی در حافظه* هنگام شروعِ بیکار، حافظهٔ موقت را بدون تحمیل سقف اجباری در حین بازی آزاد می‌کند.

## سفارشی‌سازی فهرست بازی‌ها

فهرست پیش‌فرض بازی‌های سازگار با DualSense در [`src/DualSenseStudio.App/Data/games.json`](src/DualSenseStudio.App/Data/games.json) قرار دارد. برای افزودن بازی بدون ساخت مجدد برنامه، فایل `%AppData%\DualSenseStudio\known-games.json` را با کلیدهای `nativeGames`، `notGames` و `tools` ویرایش کنید. تنظیمات و کاورهای نسخه‌های قبلی (`%LocalAppData%\GenericPad`) در اولین اجرا به‌طور خودکار منتقل می‌شوند. تاریخچهٔ کامل تغییرات نسخه‌ها در [`CHANGELOG.md`](CHANGELOG.md) ثبت شده است.

## ساخت و آزمایش از روی سورس

نیازمند ویندوز ۱۰/۱۱ نسخهٔ ۶۴ بیتی و **‎.NET 10 SDK** (برای ساخت نصاب Velopack، زمانِ اجرای ‎.NET 8 نیز لازم است). هیچ فایل باینری یا DLL در مخزن Git نگهداری نمی‌شود؛ اسکریپت [`scripts/ensure-sdl3.ps1`](scripts/ensure-sdl3.ps1) هنگام ساخت، فایل رسمی `SDL3.dll` نسخهٔ `3.4.20` را دانلود و با چک‌سام SHA-256 راستی‌آزمایی می‌کند.

<div dir="ltr">

```powershell
dotnet build DualSenseStudio.sln -c Release
dotnet test DualSenseStudio.sln -c Release
./scripts/test-ui.ps1
./scripts/build.ps1
```

</div>

- برای اجرای آزمون فشار اختیاری (۱۰۰۰ بار قطع‌ووصل شبیه‌سازی‌شدهٔ USB/IP با صدا و پیشروی ۲۴ ساعتهٔ ساعت بستهٔ ۴۸ کیلوهرتز)، پیش از اجرای تست‌ها متغیر `$env:STUDIO_STRESS='1'` را در PowerShell تنظیم کنید.
- کاوشگرهای سخت‌افزاری اختیاری با `dotnet run --project tests/DualSenseStudio.Tests/DualSenseStudio.Tests.csproj -c Release -- --hardware` (و پرچم‌های `--bt-haptics`، `--gyro`، `--edge`، `--bridge`، `--attach`، `--mic`) اجرا می‌شوند.

## حریم خصوصی، امنیت و مجوز

تنظیمات فقط روی رایانهٔ شما در `%AppData%\DualSenseStudio` ذخیره می‌شوند. برنامه **هیچ داده یا تله‌متری‌ای ارسال نمی‌کند** و تنها ارتباط شبکه‌ای آن بررسی فید به‌روزرسانی است. تحلیل صدای بازی در حالت آزمایشی صرفاً در حافظهٔ موقت انجام شده و هرگز ضبط نمی‌شود. برای گزارش خصوصی آسیب‌پذیری‌های امنیتی، فایل [`SECURITY.md`](SECURITY.md) را ببینید.

این پروژه تحت مجوز [MIT](LICENSE) منتشر شده است؛ فهرست کتابخانه‌های شخص ثالث و منابع پروتکل‌ها در [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) آمده است.

</div>
