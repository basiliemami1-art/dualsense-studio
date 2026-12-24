"""
Packs the turning controller for the website: turn.py <folder with bare###.png and glow###.png> <site/assets> <width>

Each picture holds the bare controller above what a white light bar adds to it, in grey on black, so that the page can
give it any colour. pad.webp is the first view with the light bar in blue, for the time before the others are here.
"""
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from PIL import Image, ImageChops

source, assets, width = Path(sys.argv[1]), Path(sys.argv[2]), int(sys.argv[3])
(assets / "turn").mkdir(parents=True, exist_ok=True)


def small(file: Path) -> Image.Image:
    picture = Image.open(file).convert("RGBa")
    return picture.resize((width, round(picture.height * width / picture.width)), Image.LANCZOS)


def layers(bare: Path) -> tuple[Image.Image, Image.Image]:
    # Under 2 of 255 there is only the grain of the renderer's own dithering.
    glow = small(bare.with_name(bare.name.replace("bare", "glow"))).getchannel(3).point(lambda v: max(0, v - 2))
    alpha = (body := small(bare)).getchannel(3).point(lambda v: 0 if v < 3 else v)
    return Image.merge("RGBa", [ImageChops.darker(c, alpha) for c in body.split()[:3]] + [alpha]), glow


def pack(bare: Path) -> int:
    body, glow = layers(bare)
    both = Image.new("RGBA", (width, 2 * body.height), (0, 0, 0, 255))
    both.paste(body.convert("RGBA"), (0, 0))
    both.paste(Image.merge("RGB", [glow] * 3), (0, body.height))
    file = assets / "turn" / f"{int(bare.stem[4:]):02}.webp"
    both.save(file, quality=74, alpha_quality=92, method=6)
    return file.stat().st_size


views = sorted(source.glob("bare*.png"))
with ThreadPoolExecutor(12) as pool:
    sizes = list(pool.map(pack, views))
body, glow = layers(views[0])
lit = [ImageChops.add(c, glow.point(lambda v, k=k: min(255, round(v * (k + 115) / 255)))) for c, k in zip(body.split(), (56, 123, 255))]
alpha = ImageChops.lighter(body.getchannel(3), glow)
Image.merge("RGBa", [ImageChops.darker(c, alpha) for c in lit] + [alpha]).convert("RGBA").save(assets / "pad.webp", quality=86, alpha_quality=95, method=6)
print(f"{len(sizes)} pictures, {sum(sizes) / 1e6:.2f} MB")
