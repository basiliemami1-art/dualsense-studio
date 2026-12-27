"""Check bilingual entry points, local assets, stable download URLs and what search engines read, in CI."""
import json
import re
import runpy
import tempfile
import xml.etree.ElementTree as ET
from html import unescape
from pathlib import Path
from urllib.parse import urljoin

ROOT = Path(__file__).resolve().parent.parent
site = ROOT / "site"
html = (site / "index.html").read_text(encoding="utf-8")
for doc in ["README.md", "README.fa.md", *ROOT.glob("docs/*.md")]:
    doc = ROOT / doc
    body = doc.read_text(encoding="utf-8")
    refs = re.findall(r'(?:href|src|srcset)="([^"]+)"|\]\(([^)]+)\)', body)
    for attr, link in refs:
        target = attr or link
        if target.startswith(("https://", "http://", "#")):
            continue
        assert (doc.parent / target.split("#")[0]).exists(), (doc.name, target)
    if doc.name.startswith("README"):
        for asset in ("Setup.exe", "Portable.zip"):
            assert "/releases/latest/download/DualSenseStudio-win-" + asset in body
        assert body.count("<details>") == body.count("</details>")
        assert "<table>" not in body.split("<details>")[0]
for name in re.findall(r'data-shot="(\w+)"', html):
    for lang in ["en", "fa"]:
        assert (site / f"assets/screen-{name}-{lang}.jpg").is_file()
for asset in (site / "assets").glob("*.svg"):
    ET.parse(asset)
for link in re.findall(r'href="#([^"]+)"', html):
    assert f'id="{link}"' in html, link
for patch in (site / "assets/patches").glob("*.json"):
    assert f'assets/patches/{patch.name}' in html, patch.name
# The subtitles follow each other inside the one-minute film.
cues = [[60 * int(m) + float(x) for m, x in pair] for pair in
        (re.findall(r"00:(\d\d):(\d\d\.\d{3})", line) for line in (site / "assets/promo-fa.vtt").read_text(encoding="utf-8").splitlines() if "-->" in line)]
assert len(cues) > 20 and all(a < b for a, b in cues) and all(a[1] <= b[0] for a, b in zip(cues, cues[1:])) and cues[-1][1] <= 60, cues
# The turning controller of the start page: 72 views, all of one size.
assert sorted(p.name for p in (site / "assets/turn").iterdir()) == [f"{i:02}.webp" for i in range(72)]

# ---- The built site: one address per language, as search engines need it.
build = runpy.run_path(str(ROOT / "scripts/build-site.py"))
URL, PERSIAN = build["URL"], re.compile("[\u0600-\u06ff]")
with tempfile.TemporaryDirectory() as folder:
    out = Path(folder) / "site"
    pages = build["build"](out)
    assert len(pages) == 2 * (1 + len(build["GUIDES"]))
    ids = {path: set(re.findall(r'\sid="([^"]+)"', text)) for path, text in pages.items()}
    seen, kept = {"title": set(), "description": set()}, 0
    for path, text in pages.items():
        lang, here = "fa" if path.startswith("fa/") else "en", URL + path
        assert f'<html lang="{lang}" dir="{"rtl" if lang == "fa" else "ltr"}">' in text, path
        assert "<!-- head" not in text and "data-l=" not in text and "data-fa-" not in text, path
        title, about = (unescape(re.search(p, text)[1]) for p in (r"<title>(.*?)</title>", r'<meta name="description" content="(.*?)">'))
        assert 30 <= len(title) <= 65 and 110 <= len(about) <= 165, (path, len(title), len(about))
        for kind, value in (("title", title), ("description", about)):
            assert value not in seen[kind], (path, value)
            seen[kind].add(value)
        assert len(re.findall(r"<h1\b", text)) == 1, path
        # Its own address, and the same pair of translations on both sides.
        assert re.findall(r'<link rel="canonical" href="([^"]+)">', text) == [here], path
        base = path.removeprefix("fa/")
        assert dict(re.findall(r'<link rel="alternate" hreflang="([\w-]+)" href="([^"]+)">', text)) == {"en": URL + base, "fa": URL + "fa/" + base, "x-default": URL + base}, path
        # Nothing of the other language is left in what people read.
        body = re.sub(r"<script.*?</script>|<style.*?</style>|<[^>]*\shreflang=[^>]*>[^<]*|<track[^>]*>", "", text[text.index("<body"):], flags=re.S)
        words = re.sub(r"<[^>]+>", " ", body)
        if lang == "en":
            assert not PERSIAN.search(body), (path, PERSIAN.search(body))
        else:
            assert len(PERSIAN.findall(words)) > 1500, path
            stray = [w for w in re.findall(r"(?:alt|aria-label)=\"([^\"]+)\"", body) if not PERSIAN.search(w)]
            assert not stray, (path, stray)
        if base == "guides/ps5-controller-tester/":
            assert {"pad-test", "pad-status", "measure", "pad-choice", "sample-progress", "result", "pad-keys"} <= ids[path]
            for side in ("left", "right"):
                assert all(f"{side}-{control}" in ids[path] for control in ("axes", "dot", "value", "bar"))
            assert "assets/pad-test.js" in text and "assets/pad-test.css" in text
        else:
            assert "assets/pad-test.js" not in text
        if not base:
            for guide in ("ps5-controller-tester", "ps5-controller-not-vibrating-pc"):
                readme = ROOT / ("README.fa.md" if lang == "fa" else "README.md")
                assert here + "guides/" + guide + "/" in readme.read_text(encoding="utf-8")
        # Links and files inside the site.
        for target in re.findall(r'(?:href|src|poster)="([^"]+)"', text) + re.findall(r'property="og:image" content="([^"]+)"', text):
            full = urljoin(here, unescape(target))
            if not full.startswith(URL):
                continue
            place, _, mark = full.removeprefix(URL).partition("#")
            place = place.split("?")[0]
            assert place in pages or (out / place).is_file(), (path, target)
            assert not mark or mark in ids[place], (path, target)
            kept += 1
        for data in re.findall(r'<script type="application/ld\+json">(.*?)</script>', text, re.S):
            kinds = [x["@type"] for x in json.loads(data)["@graph"]]
            assert kinds == (["TechArticle", "SoftwareApplication", "BreadcrumbList"] if "guides/" in path else ["SoftwareApplication", "VideoObject", "FAQPage"]), (path, kinds)
    places = [x.text for x in ET.parse(out / "sitemap.xml").iter("{http://www.sitemaps.org/schemas/sitemap/0.9}loc")]
    assert sorted(places) == sorted(URL + path for path in pages)
    assert not (out / "guides" / build["GUIDES"][0] / "en.html").exists()
print(f"PASS {len(pages)} built pages, {kept} links between them")
print("PASS bilingual pages, links, patches, gallery, controls and caption inventory")
