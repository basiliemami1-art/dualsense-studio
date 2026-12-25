"""Makes the app's .ico and the .png of the title bar and the site from the two renders of icon.py. Needs Pillow."""
import io, os, struct, sys
from PIL import Image, ImageFilter

folder, root = sys.argv[1], os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
assets = os.path.join(root, 'src', 'DualSenseStudio.App', 'Assets')

def trimmed(name, fill):
    """The drawing fills its square as much as other Windows icons do."""
    im = Image.open(os.path.join(folder, name)).convert('RGBA'); part = im.crop(im.getchannel('A').point(lambda v: 255 if v > 8 else 0).getbbox())
    side = round(max(part.size) / fill); out = Image.new('RGBA', (side, side)); out.paste(part, ((side - part.width) // 2, (side - part.height) // 2)); return out
full, small = trimmed('full.png', .985), trimmed('small.png', 1)

def at(size):
    # Averaged by how much of a colour shows, so that edges keep theirs.
    im = (small if size <= 32 else full).convert('RGBa').resize((size, size), Image.LANCZOS).convert('RGBA')
    return im.filter(ImageFilter.UnsharpMask(.6, 45, 0)) if size <= 48 else im

frames = [at(s) for s in (16, 20, 24, 28, 32, 40, 48, 56, 64, 72, 80, 96, 128, 192, 256)]; data = []
for f in frames:
    w = f.width
    if w >= 128:
        b = io.BytesIO(); f.save(b, 'PNG', optimize=True); data.append(b.getvalue())
    else:
        px = f.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes('raw', 'BGRA')
        data.append(struct.pack('<IiiHHIIiiII', 40, w, w * 2, 1, 32, 0, len(px), 0, 0, 0, 0) + px + bytes((w + 31) // 32 * 4 * w))
place = 6 + 16 * len(frames); head = struct.pack('<HHH', 0, 1, len(frames))
for f, d in zip(frames, data): head += struct.pack('<BBBBHHII', f.width % 256, f.width % 256, 0, 0, 1, 32, len(d), place); place += len(d)
with open(os.path.join(assets, 'app-icon.ico'), 'wb') as file: file.write(head + b''.join(data))
at(256).save(os.path.join(assets, 'app-icon.png'), optimize=True)
at(256).save(os.path.join(root, 'site', 'assets', 'icon.png'), optimize=True)
print('app-icon.ico', place, 'bytes,', len(frames), 'sizes')
