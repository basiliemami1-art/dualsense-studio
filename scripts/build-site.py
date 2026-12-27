"""Build the website: python scripts/build-site.py [out folder, _site if left out]

site/index.html holds every text in both languages. Search engines list an address, not a language switch, so each
language gets a page of its own here, and the guides in site/guides are put into the same frame:
  /  and  /fa/                               the start page
  /guides/<name>/  and  /fa/guides/<name>/   the guides
  /sitemap.xml                               every page with its translation
"""
import html as h
import json
import re
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "site"
URL = "https://basiliemami1-art.github.io/dualsense-studio/"
REPO = "https://github.com/basiliemami1-art/dualsense-studio"
SETUP = REPO + "/releases/latest/download/DualSenseStudio-win-Setup.exe"
V = "?v=v230"  # changes with the pictures, so nobody sees old ones from the browser's store
VERSION = re.search(r"<Version>([\d.]+)</Version>", (ROOT / "src/DualSenseStudio.App/DualSenseStudio.App.csproj").read_text(encoding="utf-8"))[1]
UPDATED = "2026-12-27"  # last change to the start page's text
FILM = {"date": "2026-12-25T19:49:03Z", "length": "PT1M"}
TESTER = "ps5-controller-tester"
GUIDES = [TESTER, "ps5-controller-not-vibrating-pc", "dualsense-haptics-bluetooth-pc", "connect-ps5-controller-to-pc", "dualsense-adaptive-triggers-pc", "dualsense-gyro-pc-emulators", "dualsense-apps-compared"]
LANGS = ["en", "fa"]

HOME = {
    "en": {
        "title": "DualSense Studio for Windows: PS5 haptics on PC over Bluetooth",
        "description": "Free, open-source Windows app for the PS5 DualSense and DualSense Edge: HD haptics over Bluetooth or USB, adaptive triggers, gyro aiming and DSU motion.",
        "image": ("social-preview.jpg", 1280, 640),
        "film": "DualSense Studio in one minute: PS5 controller haptics on a PC",
    },
    "fa": {
        "title": "DualSense Studio: هپتیک و تریگر دسته PS5 روی کامپیوتر",
        "description": "نرم‌افزار رایگان دسته PS5 برای ویندوز ۱۰ و ۱۱: هپتیک HD با بلوتوث یا USB، تریگر تطبیقی، نشانه‌گیری با ژیروسکوپ و پشتیبانی از DualSense Edge. متن‌باز.",
        "image": ("promo-fa.jpg", 1920, 1080),
        "film": "DualSense Studio در یک دقیقه: هپتیک دسته PS5 روی کامپیوتر",
    },
}
WORDS = {
    "en": {"language": "Language", "download": "Download", "skip": "Skip to content", "more": "More guides", "updated": "Updated", "issue": "Found a mistake? Tell us",
           "source": "Source code", "home": "Start page", "ready": "Try it with your own controller.", "get": "Download for Windows",
           "fine": "DualSense Studio is free, open source (MIT) and made for Windows 10 and 11.",
           "legal": "DualSense Studio is a community project and is not affiliated with or endorsed by Sony Interactive Entertainment. PlayStation, DualSense and DualShock are trademarks of Sony Interactive Entertainment Inc."},
    "fa": {"language": "زبان", "download": "دانلود", "skip": "رفتن به متن", "more": "راهنماهای دیگر", "updated": "به‌روزرسانی:", "issue": "اشتباهی دیدید؟ خبر بدهید",
           "source": "کد منبع", "home": "صفحهٔ اصلی", "ready": "با دستهٔ خودتان امتحانش کنید.", "get": "دانلود برای ویندوز",
           "fine": "DualSense Studio رایگان و متن‌باز (MIT) است و برای ویندوز ۱۰ و ۱۱ ساخته شده.",
           "legal": "DualSense Studio یک پروژهٔ مستقل است و هیچ ارتباطی با Sony Interactive Entertainment ندارد. PlayStation، DualSense و DualShock نشان‌های تجاری Sony Interactive Entertainment Inc. هستند."},
}


def page_path(lang, guide=None):
    return ("fa/" if lang == "fa" else "") + (f"guides/{guide}/" if guide else "")


def once(text, mark, new):
    assert text.count(mark) == 1, f"expected one {mark!r}, found {text.count(mark)}"
    return text.replace(mark, new)


def one_language(text, lang):
    """Keep the elements marked data-l="<lang>", drop the other language's."""
    out, at = [], 0
    for_lang = re.compile(r'<(\w+)\b([^>]*?)\sdata-l="(en|fa)"([^>]*)>')
    while m := for_lang.search(text, at):
        out.append(text[at:m.start()])
        depth, end = 1, m.end()
        while depth:
            t = re.compile(rf"<(/?){m[1]}\b[^>]*>").search(text, end)
            assert t, f"no end for {m[0]}"
            depth += -1 if t[1] else 1
            end = t.end()
        if m[3] == lang:
            out.append(f"<{m[1]}{m[2]}{m[4]}>" + one_language(text[m.end():t.start()], lang) + t[0])
        at = end
    text = "".join(out) + text[at:]
    # name="English" data-fa-name="Persian"
    text = re.sub(r'\s([\w-]+)="([^"]*)"\sdata-fa-\1="([^"]*)"', lambda m: f' {m[1]}="{m[3 if lang == "fa" else 2]}"', text)
    return re.sub(rf'\sdata-{"en" if lang == "fa" else "fa"}="[^"]*"', "", text)


def head(lang, guide, title, description, image, kind, data):
    esc = h.escape
    here = URL + page_path(lang, guide)
    other = "fa" if lang == "en" else "en"
    tags = [
        f"<title>{esc(title)}</title>",
        f'<meta name="description" content="{esc(description)}">',
        '<meta name="robots" content="max-image-preview:large">',
        f'<link rel="canonical" href="{here}">',
        *(f'<link rel="alternate" hreflang="{l}" href="{URL}{page_path(l, guide)}">' for l in LANGS),
        f'<link rel="alternate" hreflang="x-default" href="{URL}{page_path("en", guide)}">',
        '<meta property="og:site_name" content="DualSense Studio">',
        f'<meta property="og:type" content="{kind}">',
        f'<meta property="og:locale" content="{"fa_IR" if lang == "fa" else "en_US"}">',
        f'<meta property="og:locale:alternate" content="{"fa_IR" if other == "fa" else "en_US"}">',
        f'<meta property="og:title" content="{esc(title)}">',
        f'<meta property="og:description" content="{esc(description)}">',
        f'<meta property="og:url" content="{here}">',
        f'<meta property="og:image" content="{URL}assets/{image[0]}{V}">',
        f'<meta property="og:image:width" content="{image[1]}">',
        f'<meta property="og:image:height" content="{image[2]}">',
        '<meta name="twitter:card" content="summary_large_image">',
        '<script type="application/ld+json">' + json.dumps({"@context": "https://schema.org", "@graph": data}, ensure_ascii=False).replace("<", "\\u003c") + "</script>",
    ]
    return "\n".join(tags)


def languages(lang, guide=None):
    up = "../" * page_path(lang, guide).count("/")
    links = []
    for l, name, full in (("en", "EN", "English"), ("fa", "فا", "فارسی")):
        target = "./" if l == lang else (up + page_path(l, guide) or "./")
        current = ' aria-current="page"' if l == lang else ""
        links.append(f'<a href="{target}" hreflang="{l}" lang="{l}" aria-label="{full}"{current}>{name}</a>')
    return f'<div class="lang" role="group" aria-label="{WORDS[lang]["language"]}">{"".join(links)}</div>'


# A click on a language is remembered; the start page then opens in it.
REMEMBER = """addEventListener("click", function (e) {
    var a = e.target.closest && e.target.closest("a[hreflang]");
    if (a) try { localStorage.setItem("lang", a.hreflang); } catch (x) {}
  });"""
# Before anything is drawn: old ?lang= links, an earlier choice or a Persian browser lead from the English page to fa/.
CHOOSE = """<script>
  (function () {
    var fa = document.documentElement.lang === "fa", asked = new URLSearchParams(location.search).get("lang"), saved = null;
    if (asked !== "en" && asked !== "fa") asked = null;
    try { if (asked) localStorage.setItem("lang", asked); saved = localStorage.getItem("lang"); } catch (e) {}
    var inside = document.referrer.indexOf(location.origin + location.pathname) === 0;
    var want = asked || (fa ? "fa" : inside ? "en" : saved || (/^fa\\b/i.test(navigator.language || "") ? "fa" : "en"));
    if (want === "fa" && !fa) location.replace("fa/" + location.hash);
    if (want === "en" && fa) location.replace("../?lang=en" + location.hash);
  })();
  %s
</script>""" % REMEMBER


def read_guide(name, lang):
    top, body = (SITE / "guides" / name / f"{lang}.html").read_text(encoding="utf-8").split("\n---\n", 1)
    guide = dict(line.split(": ", 1) for line in top.splitlines())
    guide["body"] = body.strip()
    return guide


def plain(text):
    return h.unescape(re.sub(r"\s+", " ", re.sub(r"<[^>]+>", "", text))).strip()


def app(lang):
    return {
        "@type": "SoftwareApplication", "@id": URL + "#app", "name": "DualSense Studio", "url": URL + page_path(lang), "description": HOME[lang]["description"],
        "applicationCategory": "GameApplication", "operatingSystem": "Windows 10, Windows 11", "softwareVersion": VERSION, "inLanguage": LANGS,
        "downloadUrl": SETUP, "releaseNotes": REPO + "/releases/latest", "license": REPO + "/blob/main/LICENSE", "sameAs": REPO, "isAccessibleForFree": True,
        "offers": {"@type": "Offer", "price": "0", "priceCurrency": "USD"},
        "screenshot": [f"{URL}assets/screen-{s}-{lang}.jpg" for s in ("smart", "studio", "haptics", "controls")],
    }


def start_page(source, lang, guides):
    text, me = one_language(source, lang), HOME[lang]
    text = re.sub(r"(?<!\$)\{lang\}", lang, text)
    if lang == "fa":
        text = once(text, '<html lang="en" dir="ltr">', '<html lang="fa" dir="rtl">')
        text = re.sub(r"""(["'`(])assets/""", r"\1../assets/", text)
    text = once(text, "<!-- languages -->", languages(lang))
    text = once(text, "<!-- guides -->", guide_list(lang, guides, "guides/"))
    film = re.search(r'<source src="([^"]+)"', text)[1]
    faq = re.search(r'<section id="faq".*?</section>', text, re.S)[0]
    questions = [{"@type": "Question", "name": plain(q), "acceptedAnswer": {"@type": "Answer", "text": plain(re.sub(r"<pre>.*?</pre>", "", a, flags=re.S))}}
                 for q, a in re.findall(r"<summary>(.*?)</summary>(.*?)</details>", faq, re.S)]
    data = [app(lang),
            {"@type": "VideoObject", "name": me["film"], "description": me["description"], "thumbnailUrl": f"{URL}assets/{'promo-fa-poster' if lang == 'fa' else 'promo-poster'}.jpg",
             "uploadDate": FILM["date"], "duration": FILM["length"], "contentUrl": film, "inLanguage": "en"},
            {"@type": "FAQPage", "inLanguage": lang, "mainEntity": questions}]
    return once(text, "<!-- head -->", head(lang, None, me["title"], me["description"], me["image"], "website", data) + "\n" + CHOOSE)


def guide_list(lang, guides, to, leave_out=None):
    items = [f'<li><a href="{to}{name}/"><strong>{g["short"]}</strong>{g["description"]}</a></li>' for name, g in ((n, guides[n][lang]) for n in GUIDES) if name != leave_out]
    return '<ul class="guide-list">\n' + "\n".join(items) + "\n</ul>"


def label_cells(body):
    """On a phone the tables fold; each cell then needs the name of its column."""
    def table(m):
        names = [plain(x) for x in re.findall(r"<th>(.*?)</th>", m[0], re.S)]
        def row(r):
            cells = iter(names)
            return re.sub(r"<td>", lambda _: f'<td data-th="{h.escape(next(cells))}">', r[0])
        return re.sub(r"<tr>(?:(?!</tr>).)*<td>.*?</tr>", row, m[0], flags=re.S)
    return re.sub(r"<table>.*?</table>", table, body, flags=re.S)


def input_test(lang):
    fa = lang == "fa"
    def stick(side, label, trigger):
        return f"""<div class="stick">
        <div class="dial" aria-hidden="true"><i id="{side}-dot"></i></div>
        <b lang="{lang}">{label}</b>
        <div class="axes" id="{side}-axes">X —   Y —</div>
        <div class="trigger">{trigger}<span id="{side}-value">—</span></div>
        <div><i id="{side}-bar"></i></div>
      </div>"""
    return f"""<div id="pad-test">
    <div id="pad-status" role="status">{"برای تست زنده جاوااسکریپت را روشن کنید." if fa else "Enable JavaScript for the live test."}</div>
    <select id="pad-choice" hidden aria-label="{'انتخاب دسته' if fa else 'Choose a controller'}"></select>
    <div class="inputs" dir="ltr">
      {stick("left", "استیک چپ" if fa else "Left stick", "L2")}
      {stick("right", "استیک راست" if fa else "Right stick", "R2")}
    </div>
    <div id="pad-keys" dir="ltr"></div>
    <button id="measure" class="btn" disabled>{"اندازه‌گیری انحراف در ۳ ثانیه" if fa else "Measure resting offset · 3 seconds"}</button>
    <progress id="sample-progress" max="3000" value="0" hidden aria-label="{'زمان اندازه‌گیری' if fa else 'Sampling progress'}"></progress>
    <output id="result" aria-live="polite"></output>
  </div>"""


def guide_page(name, lang, guides):
    g, w = guides[name][lang], WORDS[lang]
    up, here, home = "../" * page_path(lang, name).count("/"), URL + page_path(lang, name), "../../"
    shot = f"{g['image']}-{lang}.jpg"
    body = g["body"].replace("{home}", home).replace("{download}", SETUP)
    body = re.sub(r"\{guide:([\w-]+)\}", r"../\1/", body)
    if lang == "fa":
        body = body.replace("DSX+", '<bdi dir="ltr">DSX+</bdi>')  # else the plus sign moves to the other side
    left = re.findall(r"\{[\w:-]+\}", body)
    assert not left, (name, lang, left)
    extra = ""
    visual = f'''<figure>
      <img src="{up}assets/{shot}{V}" width="1540" height="900" alt="{h.escape(g["alt"])}" {"loading=lazy" if name == TESTER else "fetchpriority=high"}>
      <figcaption>{g["caption"]}</figcaption>
    </figure>'''
    if name == TESTER:
        extra = (f'<link rel="stylesheet" href="{up}assets/pad-test.css">\n'
                 f'<script defer src="{up}assets/pad-test.js"></script>')
        visual, body = input_test(lang), body + "\n" + visual
    data = [{"@type": "TechArticle", "headline": g["title"], "description": g["description"], "inLanguage": lang, "image": f"{URL}assets/{shot}", "dateModified": g["updated"],
             "mainEntityOfPage": here, "author": {"@type": "Organization", "name": "DualSense Studio", "url": URL}, "about": {"@id": URL + "#app"}},
            app(lang),
            {"@type": "BreadcrumbList", "itemListElement": [
                {"@type": "ListItem", "position": 1, "name": "DualSense Studio", "item": URL + page_path(lang)},
                {"@type": "ListItem", "position": 2, "name": g["short"], "item": here}]}]
    return f"""<!doctype html>
<html lang="{lang}" dir="{'rtl' if lang == 'fa' else 'ltr'}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
{head(lang, name, g['title'], g['description'], (shot, 1540, 900), 'article', data)}
<meta name="theme-color" content="#0E1626">
<link rel="icon" type="image/png" href="{up}assets/icon.png{V}">
<link rel="preconnect" href="https://fonts.googleapis.com">
<link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
<link href="https://fonts.googleapis.com/css2?family=Bricolage+Grotesque:opsz,wght@12..96,700;12..96,800&family=Vazirmatn:wght@400;500;700;800&display=swap" rel="stylesheet">
<link rel="stylesheet" href="{up}assets/guide.css{V}">
{extra}
<script>
  {REMEMBER}
</script>
</head>
<body>
<a class="skip" href="#text">{w['skip']}</a>
<header class="top">
  <div class="wrap">
    <a class="brand" href="{home}"><img src="{up}assets/icon.png{V}" alt="" width="30" height="30">DualSense Studio</a>
    {languages(lang, name)}
    <a class="btn" href="{home}#setup">{w['download']}</a>
  </div>
</header>
<main id="text">
  <article>
    <h1>{g['title']}</h1>
    <p class="intro">{g['intro']}</p>
    {visual}
{label_cells(body)}
    <p class="project"><a href="{REPO}{'/blob/main/README.fa.md' if lang == 'fa' else ''}">{"راهنمای فارسی و کد پروژه در گیت‌هاب" if lang == "fa" else "Explore DualSense Studio on GitHub"}</a> · <a href="{REPO}/discussions">{"گفت‌وگو با کاربران" if lang == "fa" else "Ask the community"}</a></p>
    <p class="date">{w['updated']} <time datetime="{g['updated']}">{day(g['updated'], lang)}</time>. <a href="{REPO}/issues/new/choose">{w['issue']}</a></p>
  </article>
  <aside class="try">
    <div class="wrap">
      <div><h2>{w['ready']}</h2><p>{w['fine']}</p></div>
      <a class="btn" href="{SETUP}">{w['get']}</a>
    </div>
  </aside>
  <nav class="wrap more" aria-labelledby="more">
    <h2 id="more">{w['more']}</h2>
    {guide_list(lang, guides, '../', name)}
  </nav>
</main>
<footer>
  <div class="wrap">
    <p><a href="{home}">{w['home']}</a> <a href="{REPO}">{w['source']}</a></p>
    <p>{w['legal']}</p>
  </div>
</footer>
</body>
</html>
"""


def day(iso, lang):
    y, m, d = map(int, iso.split("-"))
    if lang == "en":
        return f"{d} {'January February March April May June July August September October November December'.split()[m - 1]} {y}"
    # Gregorian to Jalali, by the usual day count
    gy, before = y - 1600, [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334][m - 1]
    leap = y % 4 == 0 and (y % 100 != 0 or y % 400 == 0)
    n = 365 * gy + (gy + 3) // 4 - (gy + 99) // 100 + (gy + 399) // 400 + before + d - 1 + (leap and m > 2) - 79
    jy, n = 979 + 33 * (n // 12053), n % 12053
    jy, n = jy + 4 * (n // 1461), n % 1461
    if n >= 366:
        jy, n = jy + (n - 1) // 365, (n - 1) % 365
    jm, jd = (n // 31, n % 31) if n < 186 else (6 + (n - 186) // 30, (n - 186) % 30)
    name = "فروردین اردیبهشت خرداد تیر مرداد شهریور مهر آبان آذر دی بهمن اسفند".split()[jm]
    return f"{jd + 1} {name} {jy}".translate(str.maketrans("0123456789", "۰۱۲۳۴۵۶۷۸۹"))


def sitemap(guides):
    rows = []
    for guide in [None, *GUIDES]:
        for lang in LANGS:
            links = "".join(f'\n    <xhtml:link rel="alternate" hreflang="{l}" href="{URL}{page_path("en" if l == "x-default" else l, guide)}"/>' for l in [*LANGS, "x-default"])
            changed = guides[guide][lang]["updated"] if guide else UPDATED
            rows.append(f"  <url>\n    <loc>{URL}{page_path(lang, guide)}</loc>\n    <lastmod>{changed}</lastmod>{links}\n  </url>")
    return ('<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">\n'
            + "\n".join(rows) + "\n</urlset>\n")


def build(out):
    guides = {name: {lang: read_guide(name, lang) for lang in LANGS} for name in GUIDES}
    assert sorted(GUIDES) == sorted(p.name for p in (SITE / "guides").iterdir()), "GUIDES and site/guides differ"
    source = (SITE / "index.html").read_text(encoding="utf-8")
    shutil.copytree(SITE, out, ignore=lambda folder, names: ["guides", "index.html"] if Path(folder) == SITE else [])
    pages = {page_path(lang): start_page(source, lang, guides) for lang in LANGS}
    pages |= {page_path(lang, name): guide_page(name, lang, guides) for name in GUIDES for lang in LANGS}
    for path, text in pages.items():
        (out / path).mkdir(parents=True, exist_ok=True)
        (out / path / "index.html").write_text(text, encoding="utf-8", newline="\n")
    (out / "sitemap.xml").write_text(sitemap(guides), encoding="utf-8", newline="\n")
    return pages


if __name__ == "__main__":
    out = Path(sys.argv[1] if len(sys.argv) > 1 else ROOT / "_site").resolve()
    # Only an earlier build is replaced, never some other folder.
    if out.exists() and any(out.iterdir()):
        assert (out / "sitemap.xml").is_file() and (out / "assets").is_dir(), f"{out} is not an earlier build of this site"
        shutil.rmtree(out)
    elif out.exists():
        out.rmdir()
    print(f"{len(build(out))} pages in {out}")
