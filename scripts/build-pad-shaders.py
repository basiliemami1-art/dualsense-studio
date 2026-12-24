"""Compiles Controls/Pad/pad.hlsl into Assets/pad.shaders with Windows' own d3dcompiler_47.dll.

    python scripts/build-pad-shaders.py

The app ships the compiled code: it starts faster and never loads the compiler. A test checks that the file belongs
to the source by the hash it starts with. File, raw deflate: SHA-256 of the source with LF line ends, then for each
entry point in the order below its length (int32) and code.
"""
import ctypes, hashlib, os, sys, zlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP = os.path.join(ROOT, 'src', 'DualSenseStudio.App')
ENTRIES = [('Vertex', 'vs_5_0'), ('Caster', 'vs_5_0'), ('Pixel', 'ps_5_0'), ('Full', 'vs_5_0'), ('Bright', 'ps_5_0'), ('Shrink', 'ps_5_0'), ('Grow', 'ps_5_0'), ('Finish', 'ps_5_0')]

source = open(os.path.join(APP, 'Controls', 'Pad', 'pad.hlsl'), 'rb').read().replace(b'\r\n', b'\n')
compile_ = ctypes.WinDLL('d3dcompiler_47').D3DCompile
compile_.argtypes = [ctypes.c_char_p, ctypes.c_size_t, ctypes.c_char_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_char_p, ctypes.c_char_p,
                     ctypes.c_uint, ctypes.c_uint, ctypes.POINTER(ctypes.c_void_p), ctypes.POINTER(ctypes.c_void_p)]


def blob(p):
    table = ctypes.cast(ctypes.cast(p, ctypes.POINTER(ctypes.c_void_p))[0], ctypes.POINTER(ctypes.c_void_p))
    data = ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(table[3])(p)
    size = ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(table[4])(p)
    return ctypes.string_at(data, size)


raw = hashlib.sha256(source).digest()
for name, target in ENTRIES:
    code, errors = ctypes.c_void_p(), ctypes.c_void_p()
    # Each half of the file has its own registers; the other half's names must not count.
    result = compile_(source, len(source), b'pad.hlsl', None, None, name.encode(), target.encode(), 1 << 15, 0, ctypes.byref(code), ctypes.byref(errors))
    if result: sys.exit(f'{name}: {blob(errors).decode()}')
    c = blob(code)
    raw += len(c).to_bytes(4, 'little') + c
    print(f'{name}: {len(c)} bytes')
z = zlib.compressobj(9, zlib.DEFLATED, -15)
out = z.compress(raw) + z.flush()
open(os.path.join(APP, 'Assets', 'pad.shaders'), 'wb').write(out)
print(f'{len(out) / 1024:.1f} KiB')
