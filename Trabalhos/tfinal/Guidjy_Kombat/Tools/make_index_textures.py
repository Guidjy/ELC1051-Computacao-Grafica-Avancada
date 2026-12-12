"""Palette-swap data for a character's indexed sprites.

Usage: python -I Tools/make_index_textures.py <sprite folder> <palette folder> <out folder>
  e.g. python -I Tools/make_index_textures.py Assets/Characters/Aoko/Assets/Sprites \
           Assets/Characters/Aoko/Assets/Sprites/palettes Assets/Characters/Aoko/Assets/PaletteData

The character sprites are 8-bit indexed PNGs that all share one palette. Unity expands them to RGBA on import
and loses the indices, so this writes, for every <sprite folder>/*.png (top level only, not the effects):
  <out>/Indexed/<name>_idx.png   8-bit greyscale, same size, pixel value = palette index
and, for every <palette folder>/*.pal (RIFF PAL: 24-byte header, then 256 x RGBX):
  <out>/Palettes/<name>.png      256x1 RGBA; alpha comes from the sprites' tRNS chunk (index 0 is transparent)
The palette shader (PaletteSprite) reads the index texture and looks the colour up in the palette texture.
Only standard library modules are used (zlib + struct). Files whose content is unchanged aren't rewritten.
"""
import os
import struct
import sys
import zlib


def read_chunks(data):
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("not a PNG")
    pos, chunks = 8, []
    while pos < len(data):
        (length,) = struct.unpack(">I", data[pos:pos + 4])
        kind = data[pos + 4:pos + 8]
        chunks.append((kind, data[pos + 8:pos + 8 + length]))
        pos += 12 + length
    return chunks


def paeth(a, b, c):
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    if pa <= pb and pa <= pc:
        return a
    return b if pb <= pc else c


def decode_indexed(path):
    """Returns (width, height, rows of index bytes, tRNS alpha list or None)."""
    chunks = read_chunks(open(path, "rb").read())
    ihdr = next(c for k, c in chunks if k == b"IHDR")
    width, height, depth, colour, _, _, interlace = struct.unpack(">IIBBBBB", ihdr)
    if colour != 3 or depth != 8 or interlace != 0:
        raise ValueError(f"{path}: expected an 8-bit non-interlaced indexed PNG")
    raw = zlib.decompress(b"".join(c for k, c in chunks if k == b"IDAT"))
    trns = next((list(c) for k, c in chunks if k == b"tRNS"), None)

    rows, prev, stride, pos = [], bytearray(width), width, 0
    for _ in range(height):
        f = raw[pos]
        line = bytearray(raw[pos + 1:pos + 1 + stride])
        pos += 1 + stride
        if f == 1:
            for i in range(1, stride):
                line[i] = (line[i] + line[i - 1]) & 0xFF
        elif f == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 0xFF
        elif f == 3:
            for i in range(stride):
                left = line[i - 1] if i else 0
                line[i] = (line[i] + ((left + prev[i]) >> 1)) & 0xFF
        elif f == 4:
            for i in range(stride):
                left = line[i - 1] if i else 0
                upleft = prev[i - 1] if i else 0
                line[i] = (line[i] + paeth(left, prev[i], upleft)) & 0xFF
        rows.append(bytes(line))
        prev = line
    return width, height, rows, trns


def png_bytes(width, height, colour, rows):
    """colour 0 = 8-bit greyscale, 6 = RGBA."""
    def chunk(kind, payload):
        return struct.pack(">I", len(payload)) + kind + payload + struct.pack(">I", zlib.crc32(kind + payload))
    raw = b"".join(b"\x00" + r for r in rows)
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, colour, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9))
            + chunk(b"IEND", b""))


def write_if_changed(path, data):
    if os.path.exists(path) and open(path, "rb").read() == data:
        return False
    with open(path, "wb") as f:
        f.write(data)
    return True


def main():
    if len(sys.argv) != 4:
        print(__doc__)
        sys.exit(2)
    sprites, palettes, out = sys.argv[1:4]
    indexed_dir = os.path.join(out, "Indexed")
    palette_dir = os.path.join(out, "Palettes")
    os.makedirs(indexed_dir, exist_ok=True)
    os.makedirs(palette_dir, exist_ok=True)

    alpha = None
    written = 0
    names = sorted(n for n in os.listdir(sprites) if n.lower().endswith(".png"))
    for name in names:
        width, height, rows, trns = decode_indexed(os.path.join(sprites, name))
        if alpha is None and trns is not None:
            alpha = trns
        target = os.path.join(indexed_dir, os.path.splitext(name)[0] + "_idx.png")
        written += write_if_changed(target, png_bytes(width, height, 0, rows))
    print(f"index textures: {len(names)} sprites, {written} written")

    alpha = (alpha or [0]) + [255] * 256
    pal_written = 0
    pal_names = sorted(n for n in os.listdir(palettes) if n.lower().endswith(".pal"))
    for name in pal_names:
        data = open(os.path.join(palettes, name), "rb").read()
        if data[:4] != b"RIFF" or data[8:12] != b"PAL ":
            print(f"skipping {name}: not a RIFF palette")
            continue
        (count,) = struct.unpack("<H", data[22:24])
        entries = data[24:24 + 4 * count]
        row = bytearray()
        for i in range(256):
            r, g, b = entries[i * 4:i * 4 + 3] if i < count else (0, 0, 0)
            row += bytes((r, g, b, alpha[i]))
        target = os.path.join(palette_dir, os.path.splitext(name)[0] + ".png")
        pal_written += write_if_changed(target, png_bytes(256, 1, 6, [bytes(row)]))
    print(f"palettes: {len(pal_names)} found, {pal_written} written")


if __name__ == "__main__":
    main()
