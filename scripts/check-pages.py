"""Check bilingual entry points, local assets and stable download URLs in CI."""
import re
import xml.etree.ElementTree as ET
from pathlib import Path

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
for asset in re.findall(r'(?:href|src|poster)="(assets/[^"?]+)', html):
    assert (site / asset).is_file(), asset
for name in re.findall(r'data-shot="(\w+)"', html):
    for lang in ["en", "fa"]:
        assert (site / f"assets/screen-{name}-{lang}.jpg").is_file()
for asset in (site / "assets").glob("*.svg"):
    ET.parse(asset)
for link in re.findall(r'href="#([^"]+)"', html):
    assert f'id="{link}"' in html, link
for patch in (site / "assets/patches").glob("*.json"):
    assert f'assets/patches/{patch.name}' in html, patch.name
assert (site / "assets/promo-fa.vtt").read_text(encoding="utf-8").count("-->") == 25
print("PASS bilingual pages, links, patches, gallery, controls and caption inventory")
