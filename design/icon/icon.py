"""The app's icon: two hands of glass that make one controller, and a new colour where they meet.

    blender -b --factory-startup --python design/icon/icon.py -- <folder>     (Blender 5.2, Cycles)
    python design/icon/pack.py <folder>                                      (writes the .ico and .png of the app and the site)

Every shape is a distance function that is turned into a mesh here, so there is no .blend file and nothing downloaded.
Up to 32 pixels the icon comes from a version with bigger sticks."""
import bpy, numpy as np, os, sys

folder = os.path.abspath(sys.argv[sys.argv.index('--') + 1]); small = False; fine = .0065

def smin(a, b, k): h = np.clip(.5 + .5 * (b - a) / k, 0, 1); return b * (1 - h) + a * h - k * h * (1 - h)

def smax(a, b, k): return -smin(-a, -b, k)

def bone(x, y, a, b, ra, rb):
    """Like a capsule, but a field that is smooth right through: 0 on its axis, 1 on its edge."""
    ax, ay = a; bx, by = b; ux, uy = bx - ax, by - ay
    t = np.clip(((x - ax) * ux + (y - ay) * uy) / (ux * ux + uy * uy), 0, 1); t = t * t * (3 - 2 * t) * .5 + t * .5
    return ((x - ax - t * ux) ** 2 + (y - ay - t * uy) ** 2) / (ra + (rb - ra) * t) ** 2

def join(k, *fields):
    f = np.stack(fields); low = f.min(0); return low - k * np.log(np.exp(-(f - low) / k).sum(0))

def swell(field, z, high, p=2.4): return (field + (np.abs(z) / high) ** p - 1) * high * .5

def build(name, f, lo, hi, step, material, colour=None):
    axes = [np.arange(l - 2 * step, h + 2.5 * step, step) for l, h in zip(lo, hi)]
    X, Y, Z = np.meshgrid(*axes, indexing='ij')
    F = f(X, Y, Z).astype(np.float64); inside = F < 0
    n = np.array(F.shape) - 1
    corner = [(i, j, k) for i in (0, 1) for j in (0, 1) for k in (0, 1)]
    def cut(A, c): return A[c[0]:c[0] + n[0], c[1]:c[1] + n[1], c[2]:c[2] + n[2]]
    count = sum(cut(inside, c).astype(int) for c in corner)
    cell = (count > 0) & (count < 8); idx = -np.ones(cell.shape, int); idx[cell] = np.arange(cell.sum())
    at = np.argwhere(cell); total = np.zeros((len(at), 3)); hits = np.zeros(len(at))
    for a in corner:
        for d in range(3):
            if a[d]: continue
            b = list(a); b[d] = 1
            fa, fb = cut(F, a)[cell], cut(F, b)[cell]; cross = (fa < 0) != (fb < 0)
            t = np.where(cross, fa / np.where(cross, fa - fb, 1), 0)
            p = np.tile(np.array(a, float), (len(at), 1)); p[:, d] = t
            total += p * cross[:, None]; hits += cross
    P = np.array([ax[0] for ax in axes]) + (at + total / hits[:, None]) * step
    faces = []
    for d in range(3):
        e, g = (d + 1) % 3, (d + 2) % 3
        sl = [slice(None)] * 3; sl[d] = slice(0, -1); s2 = [slice(None)] * 3; s2[d] = slice(1, None)
        A, B = inside[tuple(sl)], inside[tuple(s2)]
        w = np.argwhere(A != B); w = w[(w[:, e] > 0) & (w[:, g] > 0) & (w[:, e] < n[e]) & (w[:, g] < n[g])]
        def at_cell(de, dg): q = w.copy(); q[:, e] -= de; q[:, g] -= dg; return idx[q[:, 0], q[:, 1], q[:, 2]]
        quad = np.stack([at_cell(1, 1), at_cell(0, 1), at_cell(0, 0), at_cell(1, 0)], 1)
        out = A[w[:, 0], w[:, 1], w[:, 2]]; quad[~out] = quad[~out][:, ::-1]; faces.append(quad)
    quads = np.concatenate(faces); quads = quads[(quads >= 0).all(1)]
    def value(p): return f(p[:, 0], p[:, 1], p[:, 2])
    def slope(p, h=step * .05):
        return np.stack([(value(p + h * np.eye(3)[i]) - value(p - h * np.eye(3)[i])) / (2 * h) for i in range(3)], 1)
    for _ in range(4):
        g = slope(P); move = value(P)[:, None] * g / np.maximum((g * g).sum(1, keepdims=True), .05)
        P -= np.clip(move, -step, step)
    N = slope(P, step * .25); N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(P.tolist(), [], quads.tolist()); mesh.update()
    mesh.polygons.foreach_set('use_smooth', np.ones(len(mesh.polygons), bool))
    mesh.normals_split_custom_set_from_vertices(N.tolist())
    if colour:
        c = np.ones((len(P), 4)); c[:, :3] = colour(P[:, 0], P[:, 1], P[:, 2])
        mesh.color_attributes.new('tint', 'FLOAT_COLOR', 'POINT').data.foreach_set('color', c.ravel())
    o = bpy.data.objects.new(name, mesh); bpy.context.scene.collection.objects.link(o); o.data.materials.append(material)
    return o

def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[..., None]

def ease(t): t = np.clip(t, 0, 1); return t * t * (3 - 2 * t)

def ramp(t, stops):
    """Colours along 0..1, blended in light and not in screen values."""
    at = [p for p, _ in stops]; c = np.array([linear(h)[:3] for _, h in stops])
    return np.stack([np.interp(t, at, c[:, i]) for i in range(3)], -1)

def linear(hexa):
    c = [int(hexa[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return (*[x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4 for x in c], 1)

def paint(name, colours, along=(1, 0, 0), span=(-1, 1), radial=None, glow=0, **inputs):
    """colours: one, or [(place 0..1, colour)…] along a direction or outward from a point."""
    m = bpy.data.materials.new(name)
    try: m.use_nodes = True
    except Exception: pass
    t = m.node_tree; b = next(x for x in t.nodes if x.type == 'BSDF_PRINCIPLED')
    if isinstance(colours, str): colours = [(0, colours)]
    if colours is None:
        a = t.nodes.new('ShaderNodeAttribute'); a.attribute_name = 'tint'; t.links.new(a.outputs['Color'], b.inputs['Base Color'])
        if glow: t.links.new(a.outputs['Color'], b.inputs['Emission Color']); b.inputs['Emission Strength'].default_value = glow
    elif len(colours) == 1:
        b.inputs['Base Color'].default_value = linear(colours[0][1])
        if glow: b.inputs['Emission Color'].default_value = linear(colours[0][1]); b.inputs['Emission Strength'].default_value = glow
    else:
        pos = t.nodes.new('ShaderNodeNewGeometry')
        if radial is not None:
            v = t.nodes.new('ShaderNodeVectorMath'); v.operation = 'DISTANCE'; v.inputs[1].default_value = radial; t.links.new(pos.outputs['Position'], v.inputs[0]); out = v.outputs['Value']
        else:
            v = t.nodes.new('ShaderNodeVectorMath'); v.operation = 'DOT_PRODUCT'; d = np.array(along, float); v.inputs[1].default_value = tuple(d / np.linalg.norm(d)); t.links.new(pos.outputs['Position'], v.inputs[0]); out = v.outputs['Value']
        r = t.nodes.new('ShaderNodeMapRange'); r.inputs['From Min'].default_value, r.inputs['From Max'].default_value = span; t.links.new(out, r.inputs['Value'])
        ramp = t.nodes.new('ShaderNodeValToRGB'); ramp.color_ramp.interpolation = 'EASE'; e = ramp.color_ramp.elements
        while len(e) < len(colours): e.new(.5)
        for el, (p, c) in zip(e, colours): el.position = p; el.color = linear(c)
        t.links.new(r.outputs['Result'], ramp.inputs['Fac']); t.links.new(ramp.outputs['Color'], b.inputs['Base Color'])
        if glow: t.links.new(ramp.outputs['Color'], b.inputs['Emission Color']); b.inputs['Emission Strength'].default_value = glow
    for k, v in inputs.items():
        i = b.inputs[k.replace('_', ' ')]; i.default_value = linear(v) if isinstance(v, str) else v
    return m

def lamp(name, place, size, power, colour='#ffffff', to=(0, 0, 0), sizey=None, seen=True):
    from mathutils import Vector
    l = bpy.data.lights.new(name, 'AREA'); l.energy = power; l.color = linear(colour)[:3]; l.size = size
    if sizey: l.shape = 'RECTANGLE'; l.size_y = sizey
    o = bpy.data.objects.new(name, l); o.location = place; o.rotation_euler = (Vector(to) - Vector(place)).to_track_quat('-Z', 'Y').to_euler()
    o.visible_camera = False; o.visible_glossy = seen; o.visible_transmission = False; bpy.context.scene.collection.objects.link(o); return o

def stage(width=2.12, world=.5, look=None, transform='Khronos PBR Neutral', exposure=0, sky=((0, '#1b2450'), (.45, '#5a6fae'), (.72, '#c9dcff'), (1, '#ffffff'))):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    import os
    s = bpy.context.scene; s.render.engine = 'CYCLES'; s.cycles.use_adaptive_sampling = True; s.cycles.use_denoising = True
    p = bpy.context.preferences.addons['cycles'].preferences; p.compute_device_type = 'OPTIX'; p.get_devices()
    for d in p.devices: d.use = d.type == 'OPTIX'
    s.cycles.device = 'GPU'; s.cycles.max_bounces = 12; s.cycles.transmission_bounces = 12; s.cycles.sample_clamp_indirect = 8; s.cycles.caustics_refractive = False; s.cycles.caustics_reflective = False
    s.render.film_transparent = True; s.cycles.film_transparent_glass = False; s.cycles.filter_width = 1.2
    s.view_settings.view_transform = transform; s.view_settings.exposure = exposure
    if look: s.view_settings.look = look
    w = bpy.data.worlds.new('w'); s.world = w
    try: w.use_nodes = True
    except Exception: pass
    t = w.node_tree; bg = next(x for x in t.nodes if x.type == 'BACKGROUND'); bg.inputs['Strength'].default_value = world
    # A studio of our own: a soft bright ceiling above the icon, dusk below it.
    c, x, r = t.nodes.new('ShaderNodeTexCoord'), t.nodes.new('ShaderNodeSeparateXYZ'), t.nodes.new('ShaderNodeValToRGB')
    t.links.new(c.outputs['Generated'], x.inputs['Vector']); m = t.nodes.new('ShaderNodeMapRange'); m.inputs['From Min'].default_value = -1; m.inputs['From Max'].default_value = 1
    t.links.new(x.outputs['Y'], m.inputs['Value']); t.links.new(m.outputs['Result'], r.inputs['Fac']); r.color_ramp.interpolation = 'EASE'; e = r.color_ramp.elements
    while len(e) < len(sky): e.new(.5)
    for el, (p, h) in zip(e, sky): el.position = p; el.color = linear(h)
    t.links.new(r.outputs['Color'], bg.inputs['Color'])
    cam = bpy.data.cameras.new('c'); cam.type = 'ORTHO'; cam.ortho_scale = width; o = bpy.data.objects.new('c', cam); o.location = (0, 0, 8); s.collection.objects.link(o); s.camera = o
    return s

def shoot(path, size=640, samples=160):
    s = bpy.context.scene; s.render.resolution_x = s.render.resolution_y = size; s.cycles.samples = samples
    s.render.image_settings.file_format = 'PNG'; s.render.image_settings.color_mode = 'RGBA'; s.render.image_settings.color_depth = '16'
    s.render.filepath = path; bpy.ops.render.render(write_still=True)

def dish(name, cx, cy, r, top, low, material, deep=.05, tilt=None, grip=0, step=.0065):
    """The cap of a stick: a rolled rim around a hollow for the thumb."""
    turn = np.eye(3) if tilt is None else tilt
    def f(x, y, z):
        x, y, z = x - cx, y - cy, z - low
        x, y, z = (turn[0, i] * x + turn[1, i] * y + turn[2, i] * z for i in range(3))
        q = np.hypot(x, y); h = top - low
        teeth = grip * np.clip(np.cos(np.arctan2(y, x) * 48) * 2, -1, 1) * np.exp(-((z - h * .55) / (h * .3)) ** 4) if grip else 0
        roof = h - deep * np.clip(1 - (q / (r * .80)) ** 2, 0, 1) ** 1.15
        return np.maximum(smax(q - r - teeth, z - roof, r * .22), -z) * .8
    m = r + .14
    return build(name, f, (cx - m, cy - m, low - .1), (cx + m, cy + m, top + .14), step, material)

def wings():
    """Two hands, one controller. Where the glass overlaps, the two colours meet."""
    stage(2.08, .95, exposure=.06)
    k, up = 1.13, .13
    def lobe(side):
        def f(x, y):
            x, y = x * side / k, (y - up) / k
            body = ((np.abs(x - .34) / .53) ** 3.2 + (np.abs(y - .13) / .415) ** 3.2 + 1e-9) ** (2 / 3.2)
            return join(.2, body, bone(x, y, (.49, .10), (.665, -.55), .37, .20))
        return f
    right, left = lobe(1), lobe(-1)
    def violet(x, y, z): return ramp((.25 * x + y + .75) / 1.5, [(0, '#2a10d0'), (.5, '#7a3cff'), (1, '#e08cff')])
    def green(x, y, z):
        own = ramp((-.25 * x + y + .75) / 1.5, [(0, '#0086c4'), (.5, '#0fdcb8'), (1, '#a6ffe2')])
        both = ramp((y + .4) / 1.1, [(0, '#1230d8'), (.5, '#2f86ff'), (1, '#a9dcff')])
        return mix(own, both, ease((1.02 - right(x, y)) / .05))
    glass = dict(Coat_Weight=1.0, Coat_Roughness=.03)
    build('right', lambda x, y, z: swell(right(x, y), z + .14, .2), (-.36, -.86, -.38), (1, .78, .1), fine, paint('back', None, glow=.2, Roughness=.16, **glass), violet)
    build('left', lambda x, y, z: swell(left(x, y), z - .20, .2), (-1, -.86, -.04), (.36, .78, .44), fine, paint('front', None, glow=.2, Roughness=.1, Transmission_Weight=.35, IOR=1.2, **glass), green)
    sr = .195 if small else .16
    pearl = paint('pearl', '#ffffff', Roughness=.2, Coat_Weight=1.0, Coat_Roughness=.03, glow=.3)
    dish('l', -.555, up + .14, sr, .53, .32, pearl); dish('r', .555, up + .14, sr, .19, -.02, pearl)

for small in (False, True):
    wings()
    lamp('key', (-1.2, 3.4, 4.0), 3.2, 130, sizey=1.0); lamp('fill', (2.8, -1.6, 3.6), 2.0, 26, '#b9d2ff', seen=False); lamp('rim', (0, 4.4, .7), 3.4, 70, '#d8ecff', sizey=.4)
    shoot(os.path.join(folder, 'small.png' if small else 'full.png'), 512 if small else 1024, 384 if small else 512)
