"""8-bit RGBA PNGs with the Python standard library only: read (every filter, non-interlaced, colour types 2/6), crop,
write. `save` leaves a file alone when its pixels are already the same, so a re-run changes nothing in git even where
another encoder (ffmpeg, an older zlib) wrote the bytes."""
import os, struct, zlib

SIGNATURE = b"\x89PNG\r\n\x1a\n"


class Image:
    """w × h pixels as one bytes object of RGBA rows (no filter bytes); [opaque] is written as RGB (colour type 2):
    DALi then loads it without an alpha channel (no premultiplied blending)."""

    def __init__(self, w, h, rgba, opaque=False):
        self.w, self.h, self.rgba, self.opaque = w, h, bytes(rgba), opaque

    def crop(self, x, y, w, h):
        stride, out = self.w * 4, bytearray()
        for row in range(y, y + h):
            out += self.rgba[row * stride + x * 4:row * stride + (x + w) * 4]
        return Image(w, h, out)

    def __eq__(self, other):
        return isinstance(other, Image) and (self.w, self.h, self.rgba) == (other.w, other.h, other.rgba)


def _paeth(a, b, c):
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    return a if pa <= pb and pa <= pc else b if pb <= pc else c


def read(path):
    data = open(path, "rb").read()
    if data[:8] != SIGNATURE:
        raise ValueError(path + ": not a PNG")
    pos, idat, w = 8, bytearray(), None
    while pos < len(data):
        n, kind = struct.unpack(">I4s", data[pos:pos + 8])
        body = data[pos + 8:pos + 8 + n]
        pos += 12 + n
        if kind == b"IHDR":
            w, h, depth, colour, _, _, interlace = struct.unpack(">IIBBBBB", body)
            if depth != 8 or colour not in (2, 6) or interlace:
                raise ValueError(f"{path}: only 8-bit RGB/RGBA without interlace (depth {depth}, colour {colour})")
        elif kind == b"IDAT":
            idat += body
        elif kind == b"IEND":
            break
    bpp = 4 if colour == 6 else 3
    raw, stride = zlib.decompress(bytes(idat)), w * bpp
    prev, out = bytearray(stride), bytearray()
    for y in range(h):
        f, line = raw[y * (stride + 1)], bytearray(raw[y * (stride + 1) + 1:(y + 1) * (stride + 1)])
        if f == 1:
            for i in range(bpp, stride):
                line[i] = (line[i] + line[i - bpp]) & 255
        elif f == 2:
            line = bytearray((a + b) & 255 for a, b in zip(line, prev))
        elif f == 3:
            for i in range(stride):
                line[i] = (line[i] + ((line[i - bpp] if i >= bpp else 0) + prev[i]) // 2) & 255
        elif f == 4:
            for i in range(stride):
                a, c = (line[i - bpp], prev[i - bpp]) if i >= bpp else (0, 0)
                line[i] = (line[i] + _paeth(a, prev[i], c)) & 255
        elif f != 0:
            raise ValueError(f"{path}: filter {f}")
        out += line if bpp == 4 else b"".join(bytes(line[i:i + 3]) + b"\xff" for i in range(0, stride, 3))
        prev = line
    return Image(w, h, out)


def _paeth_rows(data, w, h, bpp):
    """Filter 4 (Paeth) on every row: smooth pictures (the blurred backgrounds) compress to less than half."""
    stride, prev, out = w * bpp, bytes(w * bpp), bytearray()
    for y in range(h):
        line = data[y * stride:(y + 1) * stride]
        f = bytearray(stride)
        for i in range(stride):
            a, c = (line[i - bpp], prev[i - bpp]) if i >= bpp else (0, 0)
            f[i] = (line[i] - _paeth(a, prev[i], c)) & 255
        out += b"\x04" + f
        prev = line
    return bytes(out)


def encode(img):
    """Filter 0 on every row, zlib level 9 (the encoder shapes.py has always used); an opaque image as RGB with the
    Paeth filter."""
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)

    stride = img.w * 4
    if img.opaque:
        rgb = bytearray(img.w * img.h * 3)
        rgb[0::3], rgb[1::3], rgb[2::3] = img.rgba[0::4], img.rgba[1::4], img.rgba[2::4]
        rows = _paeth_rows(bytes(rgb), img.w, img.h, 3)
        colour = 2
    else:
        rows = b"".join(b"\x00" + img.rgba[y * stride:(y + 1) * stride] for y in range(img.h))
        colour = 6
    return (SIGNATURE + chunk(b"IHDR", struct.pack(">IIBBBBB", img.w, img.h, 8, colour, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))


def save(path, img):
    """Writes [img] unless [path] already holds exactly these pixels. Returns True when the file changed."""
    if os.path.exists(path):
        try:
            if read(path) == img:
                return False
        except ValueError:
            pass
    with open(path, "wb") as f:
        f.write(encode(img))
    return True
