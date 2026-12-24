"""Builds src/DualSenseStudio.App/Assets/pad.model, the controller of the 3D view.

    python scripts/build-pad-model.py [--preview folder] [--fine file]      (needs numpy, scipy, Pillow and contourpy)

--fine writes the same controller with a much finer skin to a file of its own, for the close-ups of the film.

The outlines are traced from the app's own picture, Assets/dualsense-studio-render.png. The body is that outline
blown up like a balloon whose skin is stiff in the middle and soft in the grips; every other part is a small lofted,
turned or pillow-shaped solid. Colours, seams, gaps and symbols are not in the mesh: they are distances to outlines
in two textures seen from above, which stay sharp at any zoom.

Units: 1 = 307.7 pixels of the picture = 36 mm. X right, Y out of the face, Z towards the player.

File (little endian, raw deflate): "PAD1", counts of vertices, indices, parts; texture width, height; the area the
textures cover (x0, z0, x1, z1); stick centre (x, y, z); 11 places for keys (position, normal, turn about it); 20
outermost points of the right half, for the camera; per part: first index, index count; vertices of 16 bytes: position
3 x float32, normal and open sky 4 x snorm8; indices uint16; two RGBA8 textures. Vertices,
indices and textures are stored byte plane by byte plane as differences.
"""
import argparse, os, struct, zlib
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from contourpy import contour_generator
from scipy import ndimage as nd, sparse
from scipy.sparse.linalg import spsolve
from scipy.spatial import Delaunay, cKDTree

parser = argparse.ArgumentParser(); parser.add_argument('--preview'); parser.add_argument('--fine')
options = parser.parse_args()
FINE = options.fine is not None
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, 'src', 'DualSenseStudio.App', 'Assets')
SCALE, CX, CY = 307.7, 768.0, 480.0
STICK = np.array([.736, .13]); WELL = .312


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


# ---- Outlines ---------------------------------------------------------------------------------------------
def distance(mask):
    """Signed distance in units, positive inside, with the staircase of the pixels taken out."""
    d = nd.distance_transform_edt(mask) - nd.distance_transform_edt(~mask)
    return nd.gaussian_filter(d.astype(np.float32), 3.2) / SCALE


def trace():
    im = np.asarray(Image.open(os.path.join(ASSETS, 'dualsense-studio-render.png')).convert('RGBA')).astype(np.float32)
    r, g, b, a = (im[..., i] for i in range(4))
    h, w = a.shape
    lum = (r + g + b) / 3
    solid = a > 215
    blue = solid & (b - r > 55) & (b > 90)
    white = solid & (lum > 95) & ~blue

    def biggest(m, n):
        l, k = nd.label(m)
        s = nd.sum(m, l, range(1, k + 1))
        return np.isin(l, np.argsort(s)[::-1][:n] + 1)

    opened = nd.binary_opening(white, iterations=3)
    plates = nd.binary_fill_holes(nd.binary_closing(biggest(opened, 2), iterations=6))
    rest = opened & ~nd.binary_dilation(plates, iterations=3)
    rest[:680] = False
    inner = biggest(rest, 2)
    body = solid.copy()
    # Without the shoulder keys above the plates and the stick modules below the chin.
    for x in range(200, 500):
        for c in (x, w - 1 - x):
            rows = np.flatnonzero(plates[:, c])
            if len(rows): body[:rows[0], c] = False
    body[673:, 480:w - 480] = False
    # The light strips are see-through in the picture; the body goes on under them.
    top = np.pad(body[:380], 40)
    body[:380] |= nd.binary_closing(top, np.ones((1, 61)))[40:-40, 40:-40]
    both = lambda m: m | m[:, ::-1]
    body, plates, inner = (both(m) for m in (body, plates, inner))
    # What lies at the outline goes on outside it, so no border runs along the edge of the body.
    near = nd.distance_transform_edt(~nd.binary_erosion(body, iterations=9), return_distances=False, return_indices=True)
    return body, plates[tuple(near)], inner[tuple(near)]


body_px, plate_px, inner_px = trace()
H, W = body_px.shape
D_body, D_plate = distance(body_px), distance(plate_px)


def sample(field, x, z, order, step):
    x, z = np.broadcast_arrays(np.asarray(x, float), np.asarray(z, float))
    first = .5 + step / 2 if step > 1 else .5
    found = nd.map_coordinates(field, [(np.atleast_1d(z) * SCALE + CY - first) / step, (np.atleast_1d(x) * SCALE + CX - first) / step], order=order, mode='nearest')
    return found if x.ndim else found[0]


def at(field, x, z, order=1):
    return sample(field, x, z, order, 1)


# ---- The balloon ------------------------------------------------------------------------------------------
STEP = 4
yy, xx = np.mgrid[STEP // 2:H:STEP, STEP // 2:W:STEP]
gx, gz = (xx + .5 - CX) / SCALE, (yy + .5 - CY) / SCALE
inside = D_body[yy, xx] > 0


def inflate():
    n = inside.sum()
    index = -np.ones(inside.shape, int)
    index[inside] = np.arange(n)
    step = STEP / SCALE
    stiff = 6.5 + (2.9 - 6.5) * smooth(.8, 1.35, np.abs(gx)) * smooth(-1.3, -.5, gz)
    stiff += (13 - stiff) * smooth(-.45, -.95, gz)            # the top edge of the real one turns down sharply
    k2 = (stiff * step) ** 2
    rows, cols, vals = [np.arange(n)], [np.arange(n)], [4 + k2[inside]]
    iy, ix = np.nonzero(inside)
    for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        j = index[np.clip(iy + dy, 0, inside.shape[0] - 1), np.clip(ix + dx, 0, inside.shape[1] - 1)]
        ok = j >= 0
        rows.append(np.arange(n)[ok]); cols.append(j[ok]); vals.append(-np.ones(ok.sum()))
    m = sparse.csr_matrix((np.concatenate(vals), (np.concatenate(rows), np.concatenate(cols))), (n, n))
    u = np.zeros(inside.shape)
    u[inside] = spsolve(m, k2[inside])
    # Close to the edge the grid is too coarse: there the height follows the smooth distance, times a slope from further in.
    d = D_body[yy, xx]
    far = d > .05
    weight = nd.gaussian_filter(far.astype(float), 5) + 1e-9
    slope = nd.gaussian_filter(np.where(far, u / np.maximum(d, .05), 0), 5) / weight
    t = smooth(.04, .16, d)
    return u, slope, t


U0, SLOPE, NEAR = inflate()


def grid(field, x, z, order=3):
    return sample(field, x, z, order, STEP)


def fullness(x, z):
    """0 at the outline, 1 where the body has its full thickness; negative outside."""
    d = at(D_body, x, z, 1)
    n = np.clip(grid(NEAR, x, z, 1), 0, 1)
    u = np.where(n >= 1, grid(U0, x, z), n * grid(U0, x, z) + (1 - n) * d * grid(SLOPE, x, z))
    u = np.minimum(u, 1)
    return np.where(d > 0, 1 - (1 - np.maximum(u, 0)) ** 2, 0)


def middle(x, z):
    s = np.clip((z + .1) / 1.65, 0, 1.2)
    return -.60 * s * s * (3 - s) / 2 * (.35 + .65 * smooth(.5, 1.3, np.abs(x))) - .055 * (x / 2) ** 2 - .10 * np.clip(-z - .35, 0, 1) ** 1.5


TOP, BOTTOM = .385, .50


def face_raw(x, z):
    return middle(x, z) + TOP * np.sqrt(fullness(x, z))


STICK_Y = float(face_raw(STICK[0], STICK[1])) + .035


def face(x, z):
    """Height of the front, with the soft mound that carries each stick."""
    y = face_raw(x, z)
    r = np.hypot(np.abs(x) - STICK[0], z - STICK[1])
    mound = STICK_Y - .115 * smooth(.35, .60, r)
    w = 1 - smooth(.36, .62, r)
    # Never higher than the skin would allow near the outline of the chin.
    return y + (np.minimum(mound, y + .09) - y) * w * smooth(0, .3, fullness(x, z))


def back(x, z):
    return middle(x, z) - BOTTOM * np.sqrt(fullness(x, z))


def normal_of(f, x, z, up):
    e = .006
    dx, dz = (f(x + e, z) - f(x - e, z)) / (2 * e), (f(x, z + e) - f(x, z - e)) / (2 * e)
    n = np.stack([-dx * up, np.full_like(dx, up * 1.), -dz * up], -1)
    # The sheet turns vertical at the outline: there the outline itself gives the direction.
    ex = (at(D_body, x + e, z) - at(D_body, x - e, z)) / (2 * e); ez = (at(D_body, x, z + e) - at(D_body, x, z - e)) / (2 * e)
    out = np.stack([-ex, np.zeros_like(ex), -ez], -1)
    out /= np.linalg.norm(out, axis=-1, keepdims=True) + 1e-9
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    full = np.sqrt(fullness(x, z))
    # On an ellipse the upright part of the normal grows with the height itself.
    edge = np.sqrt(np.clip(1 - full ** 2, 0, 1))[..., None] * out + np.stack([np.zeros_like(full), up * full, np.zeros_like(full)], -1)
    edge /= np.linalg.norm(edge, axis=-1, keepdims=True) + 1e-9
    w = smooth(.012, .06, at(D_body, x, z))[..., None]
    n = n * w + edge * (1 - w)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


# ---- Meshes -----------------------------------------------------------------------------------------------
vertices, normals, skies, indices, parts = [], [], [], [], {}


def part(name, v, n, tri, sky=None, wound=False):
    """Triangles that all wind the same way are turned to agree with the normals; wound: they are right already."""
    v, n, tri = np.asarray(v, float), np.asarray(n, float), np.asarray(tri, int)
    face_n = np.cross(v[tri[:, 1]] - v[tri[:, 0]], v[tri[:, 2]] - v[tri[:, 0]])
    good = np.linalg.norm(face_n, axis=1) > 1e-12
    tri, face_n = tri[good], face_n[good]
    if not wound and (face_n * n[tri].sum(1)).sum() < 0: tri = tri[:, ::-1]
    base = sum(len(a) for a in vertices)
    vertices.append(v); normals.append(n); skies.append(np.ones(len(v)) if sky is None else sky)
    parts[name] = (sum(len(i) * 3 for i in indices), len(tri) * 3)
    indices.append(tri + base)


def facing(p, tri, up):
    """Triangles of a sheet over the plan, wound to face up or down."""
    a, b, c = (p[tri[:, i]] for i in range(3))
    turn = (b[:, 1] - a[:, 1]) * (c[:, 0] - a[:, 0]) - (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1])
    return np.where(((turn > 0) == up)[:, None], tri, tri[:, ::-1])


def lines_at(field, level, spacing, keep):
    """Points along an outline, evenly spaced."""
    zs, xs = np.arange(0, H, 2), np.arange(0, W, 2)
    out = []
    for line in contour_generator((xs + .5 - CX) / SCALE, (zs + .5 - CY) / SCALE, field[::2, ::2]).lines(level):
        s = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(line, axis=0).T))])
        if s[-1] < .1: continue
        n = max(8, int(s[-1] / spacing))
        t = np.linspace(0, s[-1], n, endpoint=False)
        out.append(np.stack([np.interp(t, s, line[:, 0]), np.interp(t, s, line[:, 1])], -1))
    p = np.concatenate(out)
    return p[keep(p)]


def cover(field, levels, inner_step, holes=(), extra=()):
    """Points and triangles over the right half of an outline, dense where the skin bends."""
    points = np.zeros((0, 2)); tree = None

    def add(p, space):
        nonlocal points, tree
        if len(p) == 0: return
        if tree is not None: p = p[tree.query(p)[0] > space]
        points = np.concatenate([points, p]); tree = cKDTree(points)

    clear = lambda p: np.all([np.hypot(p[:, 0] - c[0], p[:, 1] - c[1]) > c[2] + .004 for c in holes], axis=0) if holes else np.ones(len(p), bool)
    for x, z, r in holes:
        for ring in (r, r + .03, r + .07, r + .12, r + .18, r + .25):
            a = np.arange(56) * 2 * np.pi / 56
            p = np.stack([x + ring * np.cos(a), z + ring * np.sin(a)], -1)
            add(p[(p[:, 0] > .02) & (at(field, p[:, 0], p[:, 1]) > .05)], .016)
    for p, space in extra: add(p, space)
    for level, spacing in levels:
        p = lines_at(field, level, spacing, lambda q: (q[:, 0] > .012) & clear(q))
        if level == levels[0][0]:
            points = np.concatenate([points, p]); tree = cKDTree(points)
        else: add(p, min(spacing * .5, level * .30 + .0015))
    axis = [q for q in np.arange(-1.5, 1.7, .02) if at(field, 0., q) > levels[0][0] + .002]
    ends = []
    for q in (axis[0], axis[-1]):
        lo, hi = q, q + (-.05 if q == axis[0] else .05)
        for _ in range(30):
            m = (lo + hi) / 2
            if at(field, 0., m) > levels[0][0] + 1e-4: lo = m
            else: hi = m
        ends.append(lo)
    points = np.concatenate([points, np.stack([np.zeros(len(axis) + 2), np.array(axis + ends)], -1)]); tree = cKDTree(points)
    gz, gx = np.mgrid[-1.5:1.7:inner_step * .866, 0:2.4:inner_step]
    gx[1::2] += inner_step / 2
    p = np.stack([gx.ravel(), gz.ravel()], -1)
    p = p[(at(field, p[:, 0], p[:, 1]) > levels[-1][0]) & (p[:, 0] > .012) & clear(p)]
    add(p, inner_step * .55)
    tri = Delaunay(points).simplices
    c = points[tri].mean(1)
    ok = at(field, c[:, 0], c[:, 1]) > levels[0][0] - .001
    for x, z, r in holes: ok &= np.hypot(c[:, 0] - x, c[:, 1] - z) > r * .998
    p = points[tri]
    area = np.abs(np.cross(np.append(p[:, 1] - p[:, 0], np.zeros((len(p), 1)), 1), np.append(p[:, 2] - p[:, 0], np.zeros((len(p), 1)), 1))[:, 2])
    return points, tri[ok & (area > 1e-9)]


def mirrored(p, tri):
    """The left half from the right one; points on the axis are shared."""
    on = np.abs(p[:, 0]) < 1e-9
    index = np.where(on, np.arange(len(p)), 0)
    index[~on] = len(p) + np.arange((~on).sum())
    return np.concatenate([p, p[~on] * [-1, 1]]), np.concatenate([tri, index[tri]])


# As few triangles as the outline and the bends need: small ones cost the graphics chip more than large ones, because
# it shades four pixels at a time along every edge. But close to the outline they must be small: seen from the side,
# larger ones leave it in teeth.
edge = [(0, .018), (.0012, .018), (.004, .018), (.009, .019), (.017, .021), (.028, .024), (.045, .030), (.070, .040), (.11, .052), (.17, .062), (.23, .070)]
if FINE: edge = [(level, .014) for level in (0, .0008, .002, .004, .007, .012, .019, .028)] + [(.040, .018), (.055, .022), (.075, .026), (.10, .030), (.14, .034), (.19, .038)]
AT_EDGE = .0004
points, tri = mirrored(*cover(D_body, edge, .040 if FINE else .080, [(STICK[0], STICK[1], WELL)]))
x, z = points.T
on_edge = at(D_body, x, z) < AT_EDGE
front_y = np.where(on_edge, middle(x, z), face(x, z)); front_n = normal_of(face, x, z, 1.)
points_b, tri_b = mirrored(*cover(D_body, edge, .048 if FINE else .095))
xb, zb = points_b.T
on_edge_b = at(D_body, xb, zb) < AT_EDGE
back_y = np.where(on_edge_b, middle(xb, zb), back(xb, zb)); back_n = normal_of(back, xb, zb, -1.)


def calm(n, p, tri, edge_only):
    """Neighbouring normals averaged near the outline, where the traced pixels still show through."""
    i = np.concatenate([tri[:, 0], tri[:, 1], tri[:, 2]]); j = np.concatenate([tri[:, 1], tri[:, 2], tri[:, 0]])
    m = sparse.csr_matrix((np.ones(len(i) * 2), (np.concatenate([i, j]), np.concatenate([j, i]))), (len(n), len(n)))
    d = at(D_body, p[:, 0], p[:, 1])
    much = (1 - smooth(edge_only, edge_only * 2.2, d))[:, None] * .7
    for _ in range(14):
        near = m @ n
        n = n * (1 - much) + near / (np.linalg.norm(near, axis=1, keepdims=True) + 1e-9) * much
        n /= np.linalg.norm(n, axis=1, keepdims=True)
    return n


def sky_below():
    """Open sky for the back: the triggers and the grips stand in each other's light."""
    gz_, gx_ = np.mgrid[-1.7:1.8:.03, -2.4:2.4:.03]
    y = np.where(at(D_body, gx_, gz_) > 0, -back(gx_, gz_), -3.)
    y = np.maximum(y, np.where((np.abs(np.abs(gx_) - 1.375) < .29) & (gz_ < -1.02), .62, -3.))
    wide = np.pad(y, 40, constant_values=-3); sky = np.zeros_like(y); n = 24
    for i in range(n):
        a = (i + .5) * 2 * np.pi / n; best = np.zeros_like(y)
        for dist in (1, 2, 3, 5, 8, 12, 18, 27, 38):
            dy, dx = int(round(np.sin(a) * dist)), int(round(np.cos(a) * dist))
            slope = (wide[40 + dy:40 + dy + y.shape[0], 40 + dx:40 + dx + y.shape[1]] - y) / (np.hypot(dx, dy) * .03)
            best = np.maximum(best, slope / np.sqrt(1 + slope * slope))
        sky += 1 - best
    f = nd.gaussian_filter(sky / n, .8)
    return np.clip(nd.map_coordinates(f, [(zb + 1.7) / .03, (xb + 2.4) / .03], order=1, mode='nearest'), 0, 1)


front_n = calm(front_n, points, tri, .10); back_n = calm(back_n, points_b, tri_b, .12)
part('body', np.concatenate([np.stack([x, front_y, z], -1), np.stack([xb, back_y, zb], -1)]), np.concatenate([front_n, back_n]), np.concatenate([facing(points, tri, True), facing(points_b, tri_b, False) + len(points)]),
     np.concatenate([np.ones(len(points)), sky_below()]), wound=True)


# Closed everywhere but at the two wells: a gap would show the background through the shell.
weld = np.unique(np.round(vertices[0], 4), axis=0, return_inverse=True)[1].ravel()[indices[0]]
weld = weld[(weld[:, 0] != weld[:, 1]) & (weld[:, 1] != weld[:, 2]) & (weld[:, 0] != weld[:, 2])]
edges = np.concatenate([weld[:, [0, 1]], weld[:, [1, 2]], weld[:, [2, 0]]])
loose = len({tuple(q) for q in edges} - {tuple(q[::-1]) for q in edges})
assert loose <= 112, f'{loose - 112} open edges in the body'


# The touchpad: a plate that follows the face, a little above it.
def px(points):
    p = np.array(points, float)
    return np.stack([(p[:, 0] - CX) / SCALE, (p[:, 1] - CY) / SCALE], -1)


def outline(points, blur, up=3):
    """Distance to a polygon given in pixels, with its corners rounded by the blur."""
    img = Image.new('L', (W * up, H * up))
    ImageDraw.Draw(img).polygon([(a * up, b * up) for a, b in points], fill=255)
    m = np.asarray(img.resize((W, H), Image.BOX), np.float32) / 255
    m = nd.gaussian_filter(m, blur) > .5 if blur else m > .5
    return distance(m)


half = [(0, 84), (90, 87), (180, 94), (250, 102), (268, 106), (272, 114), (262, 180), (254, 230), (240, 280), (224, 325), (208, 356), (190, 374), (160, 381), (0, 385)]
D_touch = outline([(CX + a, b) for a, b in half] + [(CX - a, b) for a, b in half[::-1]], 5)
D_touch = np.minimum(D_touch, D_body - .03)
D_strip_px = outline([(CX + a, b) for a, b in [(268, 104), (291, 100), (296, 120), (290, 170), (276, 240), (262, 290), (256, 320), (268, 372), (244, 340), (228, 330), (252, 250)]], 1.5)
D_strip = np.maximum(D_strip_px, D_strip_px[:, ::-1])
D_strip = np.minimum(D_strip, np.minimum(-D_touch - .006, -D_plate - .004))

LIP = .045


def plate_y(x, z):
    d = np.clip(at(D_touch, x, z) - .008, 0, LIP) / LIP
    return face(x, z) + .010 + .028 * np.sqrt(np.clip(1 - (1 - d) ** 2, 0, 1))


p, t = mirrored(*cover(D_touch, [(.008, .034), (.012, .034), (.022, .036), (.036, .040), (.056, .046), (.10, .06)], .10))
x, z = p.T
# The lip is a quarter round: its normal turns from the outline's direction to the face's.
e = .02
out = np.stack([at(D_touch, x - e, z) - at(D_touch, x + e, z), np.zeros_like(x), at(D_touch, x, z - e) - at(D_touch, x, z + e)], -1)
out /= np.linalg.norm(out, axis=-1, keepdims=True) + 1e-9
rise = np.clip((at(D_touch, x, z) - .008) / LIP, 0, 1)[:, None]
n = out * (1 - rise) * 1.3 + normal_of(face, x, z, 1.) * np.sqrt(1 - (1 - rise) ** 2)
n /= np.linalg.norm(n, axis=-1, keepdims=True)
v = np.stack([x, plate_y(x, z), z], -1)
# Its side goes straight down into the shell, so the two never cut each other at a slant.
rim = np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), 1)
rim, used = np.unique(rim, axis=0, return_counts=True); rim = rim[used == 1]
k = len(v)
side = np.concatenate([v, v - [0, .06, 0]]); side_n = np.concatenate([out, out])
edge_x, edge_z = (p[rim[:, 1]] - p[rim[:, 0]]).T
turned_ = (edge_z * out[rim[:, 0], 0] - edge_x * out[rim[:, 0], 2] > 0)[:, None]
rim = np.where(turned_, rim[:, ::-1], rim)
t = np.concatenate([facing(p, t, True), np.stack([rim[:, 0], rim[:, 1], rim[:, 1] + k], -1) + k, np.stack([rim[:, 0], rim[:, 1] + k, rim[:, 0] + k], -1) + k])
keep = np.unique(t); index = np.zeros(k * 3, int); index[keep] = np.arange(len(keep))
part('touch', np.concatenate([v, side])[keep], np.concatenate([n, side_n])[keep], index[t], wound=True)


# ---- Keys: a flat outline with a rounded top, given as rings from the skirt to the middle.
def box2(p, w, h, r):
    q = np.abs(p) - [w - r, h - r]
    return np.hypot(*np.maximum(q, 0).T) + np.minimum(np.max(q, -1), 0) - r


def convex(p, corners, r):
    """Distance to a convex polygon with corners rounded by r (negative inside)."""
    c = np.array(corners, float)
    middle_ = c.mean(0)
    inner = []
    for i in range(len(c)):
        a, b = c[i], c[(i + 1) % len(c)]
        nrm = np.array([b[1] - a[1], a[0] - b[0]]); nrm /= np.linalg.norm(nrm)
        if (middle_ - a) @ nrm > 0: nrm = -nrm
        inner.append((nrm, a @ nrm - r))
    corner = []
    for i in range(len(inner)):
        (n1, d1), (n2, d2) = inner[i - 1], inner[i]
        corner.append(np.linalg.solve(np.array([n1, n2]), [d1, d2]))
    corner = np.array(corner)
    best = np.full(len(p), 1e9); inside_ = np.ones(len(p), bool)
    for i in range(len(corner)):
        a, b = corner[i], corner[(i + 1) % len(corner)]
        ab = b - a
        t = np.clip(((p - a) @ ab) / (ab @ ab), 0, 1)
        best = np.minimum(best, np.hypot(*(p - a - t[:, None] * ab).T))
        inside_ &= p @ inner[i][0] <= inner[i][1] + 1e-12
    return np.where(inside_, -best, best) - r


def key(name, shape, top, curve, skirt, centre=(0., 0.), count=48, dome=0.):
    """curve: radius of the rounded shoulder; dome: how far the middle rises above it."""
    if FINE: count *= 3
    a = np.arange(count) * 2 * np.pi / count
    ray = np.stack([np.cos(a), np.sin(a)], -1)
    centre = np.array(centre)

    def radius(inset):
        lo, hi = np.zeros(count), np.full(count, 2.)
        for _ in range(40):
            m = (lo + hi) / 2
            deep = shape(centre + ray * m[:, None]) < -inset
            lo, hi = np.where(deep, m, lo), np.where(deep, hi, m)
        return lo

    edge_r = radius(0)
    g = np.stack([(shape(centre + ray * edge_r[:, None] + d) - shape(centre + ray * edge_r[:, None] - d)) / 2e-4 for d in ([1e-4, 0], [0, 1e-4])], -1)
    g /= np.linalg.norm(g, axis=-1, keepdims=True)
    v, n, rings = [], [], 0
    def ring(r, y, tilt):
        nonlocal rings
        q = centre + ray * r[:, None]
        v.append(np.stack([q[:, 0], np.full(count, y) if np.isscalar(y) else y, q[:, 1]], -1))
        n.append(np.stack([g[:, 0] * np.sin(tilt), np.full(count, np.cos(tilt)), g[:, 1] * np.sin(tilt)], -1)); rings += 1
    ring(edge_r, top - curve - skirt, np.pi / 2); ring(edge_r, top - curve, np.pi / 2)
    steps = 5
    for i in range(1, steps + 1):
        b = np.pi / 2 * (1 - i / steps)
        lean = dome * 1.2 / max(edge_r.mean(), .01)
        b = max(b, lean)
        ring(radius(curve * (1 - np.sin(b))), top - curve + curve * np.cos(b), b)
    inner_r, y0 = radius(curve * (1 - np.sin(b))), top - curve + curve * np.cos(b)
    for f in (.62, .25):
        ring(inner_r * f, y0 + dome * (1 - f * f), b * f)
    v = np.concatenate(v + [np.array([[centre[0], y0 + dome, centre[1]]])]); n = np.concatenate(n + [np.array([[0, 1., 0]])])
    tri = []
    for i in range(rings - 1):
        for j in range(count):
            a0, a1, b0, b1 = i * count + j, i * count + (j + 1) % count, (i + 1) * count + j, (i + 1) * count + (j + 1) % count
            tri += [(a0, a1, b1), (a0, b1, b0)]
    last = (rings - 1) * count
    tri += [(last + j, last + (j + 1) % count, len(v) - 1) for j in range(count)]
    part(name, v, n, tri)


PAD = np.array([342, 331.]); FACE = np.array([1194, 328.5])
ARROW = [(-41 / SCALE, -124 / SCALE), (41 / SCALE, -124 / SCALE), (38.5 / SCALE, -62 / SCALE), (0, -21 / SCALE), (-38.5 / SCALE, -62 / SCALE)]
arrow = lambda p: convex(p, ARROW, .045)
key('arrow', arrow, .050, .034, .09, (0, -78 / SCALE), 60, .008)
key('round', lambda p: np.hypot(*p.T) - 42.5 / SCALE, .050, .028, .09, count=48, dome=.014)
key('pill', lambda p: box2(p, 17.5 / SCALE, 31 / SCALE, 17.4 / SCALE), .024, .017, .06, count=40, dome=.004)
key('mute', lambda p: box2(p, 32.5 / SCALE, 8.2 / SCALE, 8.1 / SCALE), .020, .012, .05, count=40)


# ---- Turned parts.
def turned(name, profile, count=60):
    """profile: (radius, height) from the outside bottom to the middle; normals from its slope, split at sharp bends."""
    if FINE: count *= 3
    p = np.array(profile, float)
    seg = np.diff(p, axis=0); ln = np.hypot(*seg.T)
    nr = np.stack([-seg[:, 1], seg[:, 0]], -1) / ln[:, None]
    nr = -nr
    v, n, tri = [], [], []
    a = np.arange(count) * 2 * np.pi / count
    rows = []
    def row(r, y, m):
        rows.append(len(rows)); m = m / (np.linalg.norm(m) + 1e-12)
        v.append(np.stack([r * np.cos(a), np.full(count, y), r * np.sin(a)], -1)); n.append(np.stack([m[0] * np.cos(a), np.full(count, m[1]), m[0] * np.sin(a)], -1))
        return len(rows) - 1
    prev = None
    for i in range(len(seg)):
        before = nr[i - 1] if i > 0 and nr[i - 1] @ nr[i] > .55 else nr[i]
        after = nr[i + 1] if i + 1 < len(seg) and nr[i + 1] @ nr[i] > .55 else nr[i]
        a0 = prev if prev is not None and i > 0 and nr[i - 1] @ nr[i] > .55 else row(*p[i], before + nr[i])
        a1 = row(*p[i + 1], after + nr[i]); prev = a1
        for j in range(count):
            k = (j + 1) % count
            tri += [(a0 * count + j, a0 * count + k, a1 * count + k), (a0 * count + j, a1 * count + k, a1 * count + j)]
    part(name, np.concatenate(v), np.concatenate(n), tri)


def arc(cx, cy, r, a0, a1, n):
    t = np.radians(np.linspace(a0, a1, n))
    return [(cx + r * np.cos(q), cy + r * np.sin(q)) for q in t]


# Heights are measured from the rim of the well. The lip is polished, the inside falls away into the dark.
turned('well', [(.352, -.02), (.350, -.002)] + arc(.336, -.002, .014, 0, 90, 4)[1:] + arc(.322, -.002, .014, 90, 180, 4) + [(.306, -.03), (.296, -.10), (.292, -.24), (0, -.26)])
turned('ball', arc(0, -.30, .262, 8, 90, 7)[:-1] + [(0, -.038)])
cap = [(.075, -.09), (.10, .02), (.19, .070), (.232, .080)] + arc(.243, .104, .024, -90, 0, 4) + arc(.237, .148, .030, 0, 90, 5) + arc(.205, .148, .030, 90, 150, 4)[1:] + [(.165, .150), (.11, .141), (0, .137)]
turned('cap', cap, 80)


# ---- Shoulder keys: a side view swept across, closed softly at the ends.
def swept(name, side, width, power, bow, segments=22, taper=0.):
    """side: closed outline (z, y); bow(s): how far the slice at s in -1..1 sits back, as (dz, dy)."""
    if FINE: segments *= 2
    side = np.array(side, float)
    s_len = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(np.concatenate([side, side[:1]]), axis=0).T))])
    t = np.linspace(0, s_len[-1], 36, endpoint=False)
    closed = np.concatenate([side, side[:1]])
    ring = np.stack([np.interp(t, s_len, closed[:, i]) for i in (0, 1)], -1)
    for _ in range(1): ring = (np.roll(ring, 1, 0) + 2 * ring + np.roll(ring, -1, 0)) / 4
    centre = ring.mean(0)
    grid_ = []
    for a in np.linspace(-np.pi / 2, np.pi / 2, segments + 1):
        s = np.sign(np.sin(a)) * abs(np.sin(a)) ** (2 / power); f = max(1e-15, np.cos(a)) ** (2 / power)
        dz, dy = bow(s)
        g = centre + (ring - centre) * f * (1 - taper * max(0, s))
        grid_.append(np.stack([np.full(len(ring), s * width), g[:, 1] + dy, g[:, 0] + dz], -1))
    g = np.array(grid_)
    du = np.gradient(g, axis=0); dv = (np.roll(g, -1, 1) - np.roll(g, 1, 1))
    n = np.cross(du, dv); n /= np.linalg.norm(n, axis=-1, keepdims=True) + 1e-12
    if (n[segments // 2] * (g[segments // 2] - g[segments // 2].mean(0))).sum() < 0: n = -n
    for a, b in ((0, -1.), (-1, 1.)): n[a] = n[a + (1 if a == 0 else -1)] * .5 + [b, 0, 0]; n[a] /= np.linalg.norm(n[a], axis=-1, keepdims=True)
    r, c = g.shape[:2]
    tri = []
    for i in range(r - 1):
        for j in range(c):
            k = (j + 1) % c
            tri += [(i * c + j, i * c + k, (i + 1) * c + k), (i * c + j, (i + 1) * c + k, (i + 1) * c + j)]
    part(name, g.reshape(-1, 3), n.reshape(-1, 3), tri)


# Origin: the middle of each key on its own hinge line. The outer end of the right one is +X.
swept('bumper', [(-.10, -.10), (-.115, -.02), (-.085, .05), (-.02, .085), (.08, .09), (.16, .06), (.16, -.10)], .315, 5, lambda s: (.055 * s * s + .035 * s, -.025 * s * s - .02 * s))
swept('trigger', [(.10, .02), (-.02, .05), (-.12, .035), (-.20, -.03), (-.255, -.13), (-.275, -.25), (-.30, -.37), (-.345, -.47), (-.335, -.505), (-.28, -.50), (-.19, -.42), (-.10, -.30), (-.02, -.20), (.10, -.16)],
      .295, 6, lambda s: (.05 * s * s + .03 * s, -.02 * s * s))


# ---- Textures, seen from above -----------------------------------------------------------------------------
TW, TH = 1024, 704
X0, X1 = -2.3, 2.3
Z0 = -1.45; Z1 = Z0 + (X1 - X0) * TH / TW
tz, tx = np.mgrid[0:TH, 0:TW]
tx = X0 + (tx + .5) * (X1 - X0) / TW; tz = Z0 + (tz + .5) * (Z1 - Z0) / TH
flat = np.stack([tx.ravel(), tz.ravel()], -1)


def local(cx, cy, turn=0., p=flat):
    q = p - [(cx - CX) / SCALE, (cy - CY) / SCALE]
    c, s = np.cos(turn), np.sin(turn)
    return np.stack([q[:, 0] * c + q[:, 1] * s, -q[:, 0] * s + q[:, 1] * c], -1)


BUTTONS = [(1194, 228), (1292, 328.5), (1194, 428), (1096, 328.5)]
PILLS = [(444.5, 177, -.10), (1090.5, 177, .10)]
SPEAKER = [(720.5, 417), (744, 417), (767.5, 417), (791, 417), (814.5, 417), (732, 441), (755.7, 441), (779.3, 441), (803, 441)]
holes = np.full(len(flat), -9.)
for i in range(4): holes = np.maximum(holes, -arrow(local(PAD[0], PAD[1], i * np.pi / 2)))
for c in BUTTONS: holes = np.maximum(holes, 42.5 / SCALE - np.hypot(*local(*c).T))
for c in PILLS: holes = np.maximum(holes, -box2(local(*c), 17.5 / SCALE, 31 / SCALE, 17.4 / SCALE))
holes = np.maximum(holes, -box2(local(CX, 596), 32.5 / SCALE, 8.2 / SCALE, 8.1 / SCALE))
dots = np.full(len(flat), -9.)
for c in SPEAKER: dots = np.maximum(dots, 6.2 / SCALE - np.hypot(*local(*c).T))
dots = np.maximum(dots, -box2(local(CX, 656), 9 / SCALE, 4.4 / SCALE, 4.3 / SCALE))


# Symbols on the plastic, drawn large and kept as distances.
def signed(img, up):
    """Distances to what is drawn, only as far round it as the texture can tell."""
    m = np.asarray(img) > 127
    ys, xs = np.nonzero(m.any(1))[0], np.nonzero(m.any(0))[0]
    margin = 40
    y0, y1 = max(0, ys[0] // up - margin), min(TH, ys[-1] // up + margin); x0, x1 = max(0, xs[0] // up - margin), min(TW, xs[-1] // up + margin)
    m = m[y0 * up:y1 * up, x0 * up:x1 * up]
    d = nd.distance_transform_edt(m) - nd.distance_transform_edt(~m)
    d = nd.gaussian_filter(d.reshape(y1 - y0, up, x1 - x0, up).mean((1, 3)), .3)
    out = np.full((TH, TW), -9.)
    out[y0:y1, x0:x1] = d / up * (X1 - X0) / TW
    return out


def bezier_path(path):
    """A small reader for the M m L l H h V v C c S s Z z commands."""
    import re
    tok = re.findall(r'[a-zA-Z]|-?\d*\.?\d+', path); i = 0; pos = np.zeros(2); start = pos; out = []; line = []; last = None; cmd = ''
    num = lambda: float(tok[i])
    while i < len(tok):
        if tok[i].isalpha(): cmd = tok[i]; i += 1
        rel = cmd.islower(); c = cmd.lower()
        def take(n):
            nonlocal i
            r = [float(q) for q in tok[i:i + n]]; i += n; return r
        if c == 'm':
            if line: out.append(line)
            q = np.array(take(2)); pos = pos + q if rel else q; start = pos; line = [tuple(pos)]; cmd = 'l' if rel else 'L'; last = None
        elif c == 'l': q = np.array(take(2)); pos = pos + q if rel else q; line.append(tuple(pos)); last = None
        elif c == 'h': q = take(1)[0]; pos = np.array([pos[0] + q if rel else q, pos[1]]); line.append(tuple(pos)); last = None
        elif c == 'v': q = take(1)[0]; pos = np.array([pos[0], pos[1] + q if rel else q]); line.append(tuple(pos)); last = None
        elif c in 'cs':
            if c == 'c': q = np.array(take(6)).reshape(3, 2)
            else:
                q = np.array(take(4)).reshape(2, 2); first = (2 * pos - last if last is not None else pos) - (pos if rel else 0); q = np.concatenate([[first], q])
            if rel: q = q + pos
            for t in np.linspace(0, 1, 13)[1:]: line.append(tuple((1 - t) ** 3 * pos + 3 * (1 - t) ** 2 * t * q[0] + 3 * (1 - t) * t * t * q[1] + t ** 3 * q[2]))
            last = q[1]; pos = q[2]
        elif c == 'z': pos = start; out.append(line); line = [tuple(pos)]; last = None
        else: raise ValueError(cmd)
    if len(line) > 1: out.append(line)
    return out


UP = 4
symbols = Image.new('L', (TW * UP, TH * UP)); pen = ImageDraw.Draw(symbols)
tex = lambda a, b: (((a - CX) / SCALE - X0) / (X1 - X0) * TW * UP, ((b - CY) / SCALE - Z0) / (Z1 - Z0) * TH * UP)
unit = TW * UP / (X1 - X0) / SCALE
PS = ('M8.985 2.596v17.548l3.915 1.261V6.688c0-.69.304-1.151.794-.991.636.181.76.814.76 1.505v5.876c2.441 1.193 4.362-.002 4.362-3.153 0-3.237-1.126-4.675-4.438-5.827-1.307-.448-3.728-1.186-5.391-1.502z',
      'M13.641 18.838l6.296-2.275c.715-.258.826-.625.246-.818-.586-.192-1.637-.139-2.357.123l-4.205 1.499v-2.385l.24-.085s1.201-.42 2.913-.615c1.696-.18 3.785.029 5.437.661 1.848.601 2.041 1.472 1.576 2.072s-1.622 1.036-1.622 1.036l-8.544 3.107z',
      'M1.808 18.6c-1.9-.545-2.214-1.668-1.352-2.321.801-.585 2.159-1.051 2.159-1.051l5.616-2.013v2.313L4.205 17c-.705.271-.825.632-.239.826.586.195 1.637.15 2.343-.12L8.248 17v2.074c-.121.029-.256.044-.391.073-1.938.33-3.995.196-6.037-.479z')
for path in PS:
    for line in bezier_path(path): pen.polygon([tex(CX + (a - 12) * 3.95, 513 + (b - 12) * 3.95) for a, b in line], fill=255)
# Options: three lines. Create: a small box that shines.
def stroke(a, b, w): pen.line([tex(*a), tex(*b)], fill=255, width=int(w * unit))
for dy in (0, 7.5, 15): stroke((1088, 121 + dy), (1108, 122.5 + dy), 2.6)
box = [(433, 129), (441, 128), (443, 138), (435, 139)]
for i in range(4): stroke(box[i], box[(i + 1) % 4], 2.0)
for a, b in (((426, 126), (420, 122)), ((431, 121), (428, 114)), ((438, 119), (438.5, 112)), ((444.5, 120), (448, 114))): stroke(a, b, 2.0)
symbol = signed(symbols, UP)

# Back lettering, mirrored because the texture is seen through from above.
font = ImageFont.truetype('segoeuib.ttf', int(.165 * TW * UP / (X1 - X0)))
label = Image.new('L', (TW * UP, TH * UP)); q = ImageDraw.Draw(label)
mid_z = lambda v: (v - Z0) / (Z1 - Z0) * TH * UP
q.text((TW * UP / 2, mid_z(.02)), 'DualSense', font=font, fill=255, anchor='mm')
small = ImageFont.truetype('seguisb.ttf', int(.062 * TW * UP / (X1 - X0)))
q.text((TW * UP / 2, mid_z(.19)), 'WIRELESS  CONTROLLER', font=small, fill=255, anchor='mm')
label = label.transpose(Image.FLIP_TOP_BOTTOM)
# Flipping turned it round the middle of the picture; put it back where it belongs.
shift = int(round((mid_z(.10) - (TH * UP - mid_z(.10)))))
label = Image.fromarray(np.roll(np.asarray(label), shift, 0))
letters = signed(label, UP)

fields = lambda f: at(f, tx, tz)
inner_d = fields(distance(inner_px))


# How much of the sky each point of the front sees, with everything that stands on it.
def open_sky():
    y = np.where(fields(D_body) > 0, face(tx.ravel(), tz.ravel()).reshape(tx.shape), -2.)
    inside_touch = fields(D_touch) > .008
    y = np.where(inside_touch, plate_y(tx.ravel(), tz.ravel()).reshape(tx.shape), y)
    y = np.where(holes.reshape(tx.shape) > 0, y + .045, y)
    r = np.hypot(np.abs(tx) - STICK[0], tz - STICK[1])
    y = np.where(r < WELL, STICK_Y - .22, y)
    y = np.where(r < .262, STICK_Y + .17 * (1 - smooth(.23, .262, r)) , y)
    step = (X1 - X0) / TW
    y = y.astype(np.float32); wide = np.pad(y, 90, mode='edge')
    sky = np.zeros_like(y); n = 24
    for i in range(n):
        a = (i + .5) * 2 * np.pi / n; best = np.zeros_like(y)
        for dist in (1.5, 3, 5, 8, 12, 18, 27, 40, 60, 90):
            dy, dx = int(round(np.sin(a) * dist)), int(round(np.cos(a) * dist))
            other = wide[90 + dy:90 + dy + TH, 90 + dx:90 + dx + TW]
            slope = (other - y) / (np.hypot(dx, dy) * step)
            best = np.maximum(best, slope / np.sqrt(1 + slope * slope))
        sky += 1 - best
    return np.clip(nd.gaussian_filter(sky / n, .8), 0, 1)


SKY = open_sky()
RANGE = .16
code = lambda d: np.clip(127.5 + np.asarray(d).reshape(TH, TW) / RANGE * 127.5, 0, 255).round().astype(np.uint8)
texture0 = np.stack([code(fields(D_plate)), code(inner_d), code(np.maximum(holes, -9)), code(fields(D_strip))], -1)
texture1 = np.stack([code(symbol), code(np.maximum(dots.reshape(TH, TW), letters * 0 - 9)), code(letters), (SKY * 255).round().astype(np.uint8)], -1)

# ---- Out -------------------------------------------------------------------------------------------------
v = np.concatenate(vertices).astype('<f4'); n = np.concatenate(normals); sky = np.concatenate(skies)
idx = np.concatenate([i.reshape(-1) for i in indices]).astype('<u2')
assert len(v) < 65536
packed = np.concatenate([np.clip(np.round(n * 127), -127, 127).astype(np.int8).view(np.uint8), np.round(sky * 127).astype(np.uint8)[:, None]], -1)
# 14 bits of the mantissa are enough for a tenth of a pixel and pack far better.
bits = v.view('<u4'); bits &= np.uint32(0xFFFFFE00)


def seat(cx, cy, turn=0., reach=.10):
    """Where a key stands and how it leans with the face under it."""
    qx, qz = (cx - CX) / SCALE, (cy - CY) / SCALE
    gx_ = (float(face(qx + reach, qz)) - float(face(qx - reach, qz))) / (2 * reach); gz_ = (float(face(qx, qz + reach)) - float(face(qx, qz - reach))) / (2 * reach)
    m = np.array([-gx_, 1, -gz_]); m /= np.linalg.norm(m)
    return [qx, float(face(qx, qz)), qz, *m, turn]


# The four arrows lean together, as the cross of the real one does; the other keys each with their own spot.
cross = seat(PAD[0], PAD[1], reach=.28)
places = [cross[:6] + [turn] for turn in (-np.pi / 2, np.pi, np.pi / 2, 0.)]           # right, down, left, up
round_ = [seat(BUTTONS[i][0], BUTTONS[i][1]) for i in (1, 2, 3, 0)]                      # circle, cross, square, triangle
lean = np.mean([q[3:6] for q in round_], 0); lean /= np.linalg.norm(lean)
places += [q[:3] + list(lean) + [0.] for q in round_]
places += [seat(q[0], q[1], -q[2]) for q in PILLS] + [seat(CX, 596)]
part_v = np.concatenate([vertices[0], np.array([[1.70, .02, -1.25], [1.70, -.62, -1.42], [1.08, -.62, -1.42], [1.0, .55, .13]])])
part_v = part_v[part_v[:, 0] > 0]
hull = []
for i in range(400):                                                                    # evenly spread directions
    y_ = 1 - 2 * (i + .5) / 400; a_ = i * 2.39996; r_ = np.sqrt(1 - y_ * y_)
    if r_ * np.cos(a_) >= 0: hull.append(int(np.argmax(part_v @ [r_ * np.cos(a_), y_, r_ * np.sin(a_)])))
hull = part_v[list(dict.fromkeys(hull))]
while len(hull) > 20:                                                                   # drop the one nearest to another
    gap = np.linalg.norm(hull[:, None] - hull[None], axis=-1) + np.eye(len(hull)) * 9
    hull = np.delete(hull, np.unravel_index(gap.argmin(), gap.shape)[0], 0)
names = ['body', 'touch', 'arrow', 'round', 'pill', 'mute', 'well', 'ball', 'cap', 'bumper', 'trigger']
head = b'PAD1' + struct.pack('<5i', len(v), len(idx), len(names), TW, TH) + struct.pack('<7f', X0, Z0, X1, Z1, STICK[0], STICK_Y, STICK[1])
head += np.array(places, '<f4').tobytes() + np.array(hull, '<f4').tobytes() + b''.join(struct.pack('<2i', *parts[k]) for k in names)
# Column by column and as differences: neighbours are alike, which is what deflate looks for.
planes = np.concatenate([v.view(np.uint8).reshape(len(v), 12), packed], -1).T
planes = np.diff(planes, axis=1, prepend=np.zeros((16, 1), np.uint8)).astype(np.uint8)
i2 = np.diff(idx.astype(np.int32), prepend=0).astype('<u2').view(np.uint8).reshape(-1, 2).T
tex_ = np.concatenate([texture0, texture1], -1).transpose(2, 0, 1)
tex_ = np.diff(tex_, axis=2, prepend=np.zeros((8, TH, 1), np.uint8)).astype(np.uint8)
raw = head + planes.tobytes() + i2.tobytes() + tex_.tobytes()
z_ = zlib.compressobj(9, zlib.DEFLATED, -15); out = z_.compress(raw) + z_.flush()
path = options.fine or os.path.join(ASSETS, 'pad.model')
open(path, 'wb').write(out)
print(f'{len(v)} vertices, {len(idx) // 3} triangles, {len(raw) / 1e6:.1f} MB, {len(out) / 1024:.0f} KiB packed')
for k in names: print(f'  {k}: {parts[k][1] // 3} triangles')
for q in places: print('  key at', np.round(q, 3))
print(f'  shoulder keys: middle of the body at x 1.39 z -1.2 is {float(middle(1.39, -1.2)):.3f}')

folder = options.preview
if folder:
    Image.fromarray(texture0[..., :3]).save(os.path.join(folder, 'tex0.png')); Image.fromarray(np.concatenate([texture1[..., 0], texture1[..., 2], texture1[..., 3], texture0[..., 3]], 0)).save(os.path.join(folder, 'tex1.png'))
