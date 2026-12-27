"""Draws src/Tributary.App/tributary.ico: three streams joining into one. No dependencies."""
import struct, zlib, pathlib
def png(n):
    px = bytearray(); S = 3
    def inside(x, y):
        r, a, b = .2, abs(x - .5) - .3, abs(y - .5) - .3
        if (max(a, 0) ** 2 + max(b, 0) ** 2) ** .5 > r: return None
        for s, c in ((.22, (240, 180, 76)), (.78, (92, 196, 178)), (.5, (232, 236, 238))):
            t = min(max((x - .16) / .46, 0), 1); t = t * t * (3 - 2 * t); w = .048 if s != .5 else .055
            if .14 < x < .86 and abs(y - (s + (.5 - s) * t)) < w: return c if x < .62 else (232, 236, 238)
        return (28, 33, 37)
    for j in range(n):
        px.append(0)
        for i in range(n):
            q = [inside((i + (a + .5) / S) / n, (j + (b + .5) / S) / n) for a in range(S) for b in range(S)]; k = [c for c in q if c]
            px += bytes([sum(c[z] for c in k) // len(k) for z in range(3)] + [255 * len(k) // len(q)]) if k else bytes(4)
    ch = lambda t, d: struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d))
    return b'\x89PNG\r\n\x1a\n' + ch(b'IHDR', struct.pack('>IIBBBBB', n, n, 8, 6, 0, 0, 0)) + ch(b'IDAT', zlib.compress(bytes(px), 9)) + ch(b'IEND', b'')
sizes = [16, 24, 32, 48, 256]; imgs = [png(n) for n in sizes]; off = 6 + 16 * len(sizes); out = struct.pack('<HHH', 0, 1, len(sizes))
for n, d in zip(sizes, imgs): out += struct.pack('<BBBBHHII', n % 256, n % 256, 0, 0, 1, 32, len(d), off); off += len(d)
(pathlib.Path(__file__).parent.parent / 'src/Tributary.App/tributary.ico').write_bytes(out + b''.join(imgs))
