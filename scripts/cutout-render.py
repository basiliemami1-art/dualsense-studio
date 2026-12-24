"""Make the transparent controller render from the navy studio render.

The source photo sits on a uniform navy stage (about RGB 14,20,34) with a soft black contact
shadow. Background is only what is reachable from the image border through stage-coloured
pixels, so black plastic inside the silhouette is never cut out. Shadows become black with
alpha, and the anti-aliased rim is unmixed from the navy so it shows no fringe on light themes.

    python scripts/cutout-render.py SOURCE.png OUT.png
"""
import sys
import numpy as np
from PIL import Image
from scipy import ndimage

SHADOW_STRENGTH = 0.85   # black alpha where the stage was fully dark
src, out = sys.argv[1], sys.argv[2]
rgb = np.asarray(Image.open(src).convert("RGB")).astype(np.float64)
h, w, _ = rgb.shape

# Stage colour from the four corners.
corners = np.concatenate([rgb[:40, :40], rgb[:40, -40:], rgb[-40:, :40], rgb[-40:, -40:]]).reshape(-1, 3)
bg = np.median(corners, axis=0)

# A stage or shadow pixel is the stage colour scaled by k (0 = black shadow, 1 = stage).
k = (rgb @ bg) / (bg @ bg)
residual = np.linalg.norm(rgb - k[..., None] * bg, axis=2)
stageish = (residual < 4.5) & (k < 1.12)

# Background = stage-coloured pixels connected to the border.
labels, _ = ndimage.label(stageish)
border = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
background = np.isin(labels, border[border > 0])
# Close pinholes (single noisy pixels inside the stage) without eating into the controller.
background = ndimage.binary_closing(background, iterations=2) | background
# Specks outside the silhouette (render noise) are not part of the controller: keep only large parts.
parts, count = ndimage.label(~background)
sizes = ndimage.sum(np.ones_like(k), parts, range(1, count + 1))
background |= ~np.isin(parts, 1 + np.flatnonzero(sizes >= 5000))

controller = ~background
# The render's shadow carries grain; smooth it with a normalised blur that only sees the stage.
weight = ndimage.gaussian_filter(background.astype(float), 2.5)
shade = ndimage.gaussian_filter(np.where(background, np.clip(1 - k, 0, 1), 0), 2.5) / np.maximum(weight, 1e-6)
k = np.where(background, 1 - shade, k)
alpha = np.where(background, np.clip(1 - k, 0, 1) * SHADOW_STRENGTH, 1.0)
color = np.where(background[..., None], 0.0, rgb)

# Unmix the rim: for controller pixels within 2 px of the stage, take the colour of the nearest
# pixel 3+ px inside and solve p = a*F + (1-a)*B for a.
dist_in = ndimage.distance_transform_edt(controller)
rim = controller & (dist_in <= 2.5)
core = controller & (dist_in >= 3)
_, (iy, ix) = ndimage.distance_transform_edt(~core, return_indices=True)
F = rgb[iy, ix]
# The stage behind a rim pixel may itself be shadowed: use the darkest plausible stage (k of the
# nearest background pixel).
_, (by, bx) = ndimage.distance_transform_edt(~background, return_indices=True)
B = np.clip(k[by, bx], 0, 1)[..., None] * bg
d = F - B
den = np.sum(d * d, axis=2)
a = np.clip(np.sum((rgb - B) * d, axis=2) / np.maximum(den, 1e-6), 0, 1)
usable = rim & (den > 30 ** 2)            # dark plastic too close to the stage keeps alpha 1
alpha = np.where(usable, a, alpha)
color = np.where(usable[..., None], F, color)
# Shadow showing through a partly transparent rim pixel.
under = np.clip(1 - k[by, bx], 0, 1) * SHADOW_STRENGTH
alpha = np.where(usable, a + (1 - a) * under, alpha)
color = np.where(usable[..., None], (F * a[..., None]) / np.maximum(alpha, 1e-6)[..., None], color)

# The shadow fades out before the picture ends, so the app needs no mask over it.
def fade(n):
    x = (np.arange(n) + .5) / n
    return np.clip(np.minimum(x, 1 - x) / .055, 0, 1)
alpha = alpha * fade(alpha.shape[0])[:, None] * fade(alpha.shape[1])[None, :]
color = np.where(np.round(alpha * 255)[..., None] > 0, color, 0)

rgba = np.dstack([np.clip(color, 0, 255), np.clip(alpha * 255, 0, 255)]).round().astype(np.uint8)
Image.fromarray(rgba, "RGBA").save(out, optimize=True)
print(f"stage {bg.round(1)}, background {background.mean():.1%}, rim unmixed {usable.sum()} px")
