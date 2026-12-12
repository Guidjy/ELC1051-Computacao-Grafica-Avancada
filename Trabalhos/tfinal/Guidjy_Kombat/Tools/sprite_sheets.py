"""Contact sheets of sprite groups, for identifying which frames an animation or effect uses.

    python -I Tools/sprite_sheets.py <sprite folder> <out dir> [group ...]

Sprites are named aokGGFF.png (GG = group, FF = frame; effect groups may use more digits). Each sheet shows
one group: every frame cropped to the group's shared bounding box (so movement inside the canvas stays
visible), on a grey checkerboard, labelled with its file name and image size. Without groups, every group in
the folder gets a sheet.
"""
import collections
import os
import re
import sys

import cv2
import numpy as np

CELL = 150        # max cell size in pixels
LABEL = 16
PER_ROW = 8


def load(path):
    img = cv2.imread(path, cv2.IMREAD_UNCHANGED)
    if img is None:
        return None
    if img.ndim == 2:
        img = cv2.cvtColor(img, cv2.COLOR_GRAY2BGRA)
    elif img.shape[2] == 3:
        img = cv2.cvtColor(img, cv2.COLOR_BGR2BGRA)
    return img


def checker(h, w):
    y, x = np.mgrid[0:h, 0:w]
    c = (((x // 8) + (y // 8)) % 2) * 30 + 90
    return np.dstack([c, c, c]).astype(np.uint8)


def group_of(name):
    m = re.match(r"aok(\d\d)(\d+)$", name)
    return m.group(1) if m else None


def sheet(folder, names):
    images = [(n, load(os.path.join(folder, n + ".png"))) for n in names]
    images = [(n, im) for n, im in images if im is not None]
    if not images:
        return None
    # Shared bounding box (in each image's own coordinates; frames of one group share a canvas size).
    h = max(im.shape[0] for _, im in images)
    w = max(im.shape[1] for _, im in images)
    alpha = np.zeros((h, w), bool)
    for _, im in images:
        alpha[:im.shape[0], :im.shape[1]] |= im[..., 3] > 0
    ys, xs = np.nonzero(alpha)
    if len(xs) == 0:
        y0, y1, x0, x1 = 0, h, 0, w
    else:
        y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
    scale = min(1.0, CELL / max(y1 - y0, x1 - x0))
    cw, ch = int((x1 - x0) * scale) + 4, int((y1 - y0) * scale) + 4 + LABEL

    rows = (len(images) + PER_ROW - 1) // PER_ROW
    out = np.full((rows * ch, min(len(images), PER_ROW) * cw, 3), 40, np.uint8)
    for i, (n, im) in enumerate(images):
        canvas = np.zeros((h, w, 4), np.uint8)
        canvas[:im.shape[0], :im.shape[1]] = im
        crop = canvas[y0:y1, x0:x1]
        crop = cv2.resize(crop, (max(1, int(crop.shape[1] * scale)), max(1, int(crop.shape[0] * scale))),
                          interpolation=cv2.INTER_AREA)
        bg = checker(crop.shape[0], crop.shape[1]).astype(np.float32)
        a = crop[..., 3:4].astype(np.float32) / 255
        tile = (crop[..., :3] * a + bg * (1 - a)).astype(np.uint8)
        r, c = divmod(i, PER_ROW)
        oy, ox = r * ch, c * cw
        out[oy + LABEL + 2:oy + LABEL + 2 + tile.shape[0], ox + 2:ox + 2 + tile.shape[1]] = tile
        cv2.putText(out, f"{n[3:]} {im.shape[1]}x{im.shape[0]}", (ox + 2, oy + 12),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.35, (255, 255, 255), 1, cv2.LINE_AA)
    return out


def main():
    folder, out_dir = sys.argv[1], sys.argv[2]
    wanted = set(sys.argv[3:])
    os.makedirs(out_dir, exist_ok=True)
    groups = collections.defaultdict(list)
    for f in sorted(os.listdir(folder)):
        if not f.lower().endswith(".png"):
            continue
        n = f[:-4]
        g = group_of(n)
        if g and (not wanted or g in wanted):
            groups[g].append(n)
    for g, names in sorted(groups.items()):
        img = sheet(folder, names)
        if img is not None:
            cv2.imwrite(os.path.join(out_dir, f"group_{g}.png"), img)
            print(f"group {g}: {len(names)} frames")


if __name__ == "__main__":
    main()
