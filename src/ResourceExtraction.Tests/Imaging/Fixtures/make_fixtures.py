# Generates the synthetic PNG fixtures for IndexedPngTests (no game data). Run: python3 make_fixtures.py
# Written by hand with zlib + struct so each row's PNG filter type can be forced (PIL cannot).
import struct, zlib, os

def chunk(t, d):
    return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))

def paeth(a, b, c):
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    return a if pa <= pb and pa <= pc else (b if pb <= pc else c)

def filt(ft, row, prev, bpp):
    out = bytearray([ft])
    for i, x in enumerate(row):
        a = row[i - bpp] if i >= bpp else 0
        b = prev[i]
        c = prev[i - bpp] if i >= bpp else 0
        pred = [0, a, b, (a + b) // 2, paeth(a, b, c)][ft]
        out.append((x - pred) & 255)
    return bytes(out)

def png(w, h, ctype, depth, rows, filters, plte=None, trns=None, bpp=1, truncate=None):
    raw, prev = b"", bytes(len(rows[0]))
    for r, ft in zip(rows, filters):
        raw += filt(ft, r, prev, bpp)
        prev = bytes(r)
    data = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, depth, ctype, 0, 0, 0))
    if plte: data += chunk(b"PLTE", bytes(v for c in plte for v in c))
    if trns: data += chunk(b"tRNS", bytes(trns))
    data += chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")
    return data[:truncate] if truncate else data

pal = [(0, 0, 0), (255, 0, 0), (0, 255, 0), (0, 0, 255), (10, 20, 30), (40, 50, 60), (70, 80, 90), (200, 210, 220)]
a = [[0, 1, 2, 3], [4, 5, 6, 7], [3, 2, 1, 0]]
b = [[7, 6, 5, 4], [4, 5, 7, 7], [1, 1, 2, 6], [0, 3, 3, 5], [2, 7, 1, 4]]
d = os.path.dirname(os.path.abspath(__file__))
def w(n, data): open(os.path.join(d, n), "wb").write(data)
w("indexed-4x3.png", png(4, 3, 3, 8, a, [0, 1, 2], pal, [0]))          # filters None, Sub, Up
w("indexed-4x5-filters.png", png(4, 5, 3, 8, b, [0, 1, 2, 3, 4], pal))  # filters 0..4, no tRNS
w("rgba-2x2.png", png(2, 2, 6, 8, [[255, 0, 0, 255] * 2, [0, 255, 0, 128] * 2], [0, 0], bpp=4))
w("indexed-4bit.png", png(4, 1, 3, 4, [[0x01, 0x23]], [0], pal))
w("truncated.png", png(4, 3, 3, 8, a, [0, 1, 2], pal, [0], truncate=60))

# Crafted negatives: huge header + tiny IDAT, corrupt zlib stream, PLTE length not a multiple of 3.
hdr = lambda w, h: chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 3, 0, 0, 0))
sig = b"\x89PNG\r\n\x1a\n"
w("huge-header.png", sig + hdr(16384, 16384) + chunk(b"PLTE", b"\0\0\0") + chunk(b"IDAT", zlib.compress(b"\0" * 16)) + chunk(b"IEND", b""))
w("bad-zlib.png", sig + hdr(4, 3) + chunk(b"PLTE", b"\0\0\0") + chunk(b"IDAT", b"\x78\x9c" + b"\xff" * 20) + chunk(b"IEND", b""))
w("bad-plte.png", sig + hdr(1, 1) + chunk(b"PLTE", b"\0\0\0\0") + chunk(b"IDAT", zlib.compress(b"\0\0")) + chunk(b"IEND", b""))
