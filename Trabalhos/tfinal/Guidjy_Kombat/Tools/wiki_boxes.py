"""Extracts Aoko's hurtboxes and hitboxes from the Mizuumi wiki's move images.

The wiki images show one frame of each move with boxes drawn over the sprite as translucent fills (35% alpha):
green = hurtbox, red = hitbox, grey = pushbox (ignored), yellow = clash (ignored). Thumbnails ("175px-...")
are at about 1x our sprite scale, full-size images at 2x.

For every normal:
  1. align: template-match each sprite frame of the move (cropped, scaled) against the image and keep the best
     frame / scale / offset;
  2. un-blend: knowing the sprite colour under every pixel, find which stack of box fills (up to 3 layers)
     explains the observed colour; that gives "covered by a hurtbox" and "covered by a hitbox" masks;
  3. map the masks back to sprite-canvas pixels and cover them with a few rectangles (only the union of the
     boxes matters for collision).

Output: Tools/out/aoko_boxes.json  {move: {sprite, scale, score, hurtboxes, hitboxes}}, read by
build_aoko_spec.py, plus check images in Tools/out/boxcheck/ (wiki image | our sprite with the boxes).

Usage:  python -I Tools/wiki_boxes.py
"""
import glob
import itertools
import json
import os
import sys

import cv2
import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "Tools"))
import build_aoko_spec as spec  # noqa: E402  (sprite mapping)

WIKI_JSON = os.path.join(ROOT, "Tools", "out", "aoko_moves.json")
OUT = os.path.join(ROOT, "Tools", "out", "aoko_boxes.json")
CHECK_DIR = os.path.join(ROOT, "Tools", "out", "boxcheck")
CANVAS = 256

FILL_ALPHA = 89 / 255
COLOURS = {
    "G": (66, 224, 68),     # hurtbox
    "R": (221, 68, 68),     # hitbox
    "K": (194, 197, 197),   # pushbox
    "Y": (230, 220, 70),    # clash / special box
}
# Which wiki image to use per move when the move's block has several.
IMAGE_OVERRIDE = {"4[C]": None}


def files_dir():
    dirs = glob.glob(os.path.join(ROOT, "Reference", "Mizuumi", "*_files"))
    if not dirs:
        sys.exit("No '<page>_files' folder in Reference/Mizuumi (save the page as 'Webpage, Complete').")
    return dirs[0]


def load_rgba(path):
    return np.asarray(Image.open(path).convert("RGBA")).astype(np.float32) / 255.0


def premultiply(img):
    out = img.copy()
    out[..., :3] *= out[..., 3:4]
    return out


# ---------------------------------------------------------------------------- alignment

def scales(base):
    """Thumbnails show the sprite at roughly 0.8x-1.8x ours; full-size images at twice that."""
    lo, hi = (0.8, 1.8) if base < 1.5 else (1.6, 3.6)
    return np.arange(lo, hi + 1e-6, (hi - lo) / 50)

def edges(rgba):
    """Tint-invariant feature: gradient magnitude of the premultiplied luminance (box fills only add a constant
    tint, so edges inside boxes survive, scaled)."""
    pm = premultiply(rgba)
    lum = cv2.cvtColor(np.ascontiguousarray(pm[..., :3]), cv2.COLOR_RGB2GRAY)
    lum = cv2.GaussianBlur(lum, (3, 3), 0)
    gx = cv2.Sobel(lum, cv2.CV_32F, 1, 0)
    gy = cv2.Sobel(lum, cv2.CV_32F, 0, 1)
    return cv2.magnitude(gx, gy)


_sprite_cache = {}


def sprite_crop(name):
    if name not in _sprite_cache:
        sp = load_rgba(os.path.join(spec.SPRITES, name + ".png"))
        ys, xs = np.nonzero(sp[..., 3] > 0.5)
        _sprite_cache[name] = None if len(xs) == 0 else (sp[ys.min():ys.max() + 1, xs.min():xs.max() + 1],
                                                          int(xs.min()), int(ys.min()))
    return _sprite_cache[name]


def strip_lines(e):
    """Removes long horizontal/vertical straight edges (the box outlines) from an edge map."""
    strong = (e > np.percentile(e[e > 0], 60) if (e > 0).any() else e > 0).astype(np.uint8)
    lines = cv2.morphologyEx(strong, cv2.MORPH_OPEN, np.ones((1, 13), np.uint8)) |         cv2.morphologyEx(strong, cv2.MORPH_OPEN, np.ones((13, 1), np.uint8))
    lines = cv2.dilate(lines, np.ones((3, 3), np.uint8))
    out = e.copy()
    out[lines > 0] = 0
    return out


def is_body(name):
    """Character frames only (effects are small or sparse)."""
    c = sprite_crop(name)
    return c is not None and c[0].shape[0] >= 60 and (c[0][..., 3] > 0.5).sum() >= 1500


def wiki_silhouette(wiki):
    """Opaque pixels of the wiki image (sprite; box fills are translucent), minus the 1 px outlines."""
    m = (wiki[..., 3] > 0.97).astype(np.uint8)
    return cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8)).astype(np.float32)


def align_iou(wiki, sprite_names, scale_list):
    """Best (iou, sprite, scale, ox, oy, bx, by) by silhouette IoU; wiki pixel = (canvas - b) * scale + o."""
    w = wiki_silhouette(wiki)
    pad = 40
    wp = cv2.copyMakeBorder(w, pad, pad, pad, pad, cv2.BORDER_CONSTANT, value=0)
    best = None
    for name in sprite_names:
        c = sprite_crop(name)
        if c is None:
            continue
        crop, bx, by = c
        for scale in scale_list:
            t = cv2.resize((crop[..., 3] > 0.5).astype(np.float32), None, fx=scale, fy=scale,
                           interpolation=cv2.INTER_AREA)
            t = (t > 0.5).astype(np.float32)
            th, tw = t.shape
            if th >= wp.shape[0] or tw >= wp.shape[1]:
                continue
            inter = cv2.matchTemplate(wp, t, cv2.TM_CCORR)
            win = cv2.matchTemplate(wp, np.ones_like(t), cv2.TM_CCORR)
            iou = inter / (win + t.sum() - inter + 1e-6)
            _, score, _, (x, y) = cv2.minMaxLoc(iou)
            cand = (float(score), name, float(scale), x - pad, y - pad, bx, by)
            if best is None or cand[0] > best[0]:
                best = cand
    return best


def align(wiki, sprite_names, scale_list, top=None):
    """Best (score, sprite, scale, ox, oy, bx, by) with wiki pixel = (canvas - b) * scale + o.
    With top=n, returns the n best (one per sprite) instead."""
    wiki_e = strip_lines(edges(wiki))
    best = None
    ranked = []
    for name in sprite_names:
        c = sprite_crop(name)
        if c is None:
            continue
        crop, bx, by = c
        for scale in scale_list:
            h = max(8, int(round(crop.shape[0] * scale)))
            w = max(8, int(round(crop.shape[1] * scale)))
            t = cv2.resize(crop, (w, h), interpolation=cv2.INTER_AREA if scale < 1 else cv2.INTER_LINEAR)
            te = edges(t)
            pad = max(h, w)
            img = cv2.copyMakeBorder(wiki_e, pad, pad, pad, pad, cv2.BORDER_CONSTANT, value=0)
            res = cv2.matchTemplate(img, te, cv2.TM_CCORR_NORMED)
            _, score, _, (x, y) = cv2.minMaxLoc(res)
            cand = (float(score), name, float(scale), x - pad, y - pad, bx, by)
            if best is None or cand[0] > best[0]:
                best = cand
            ranked.append(cand)
    if top:
        per = {}
        for c in sorted(ranked, reverse=True):
            per.setdefault(c[1], c)
        return sorted(per.values(), reverse=True)[:top]
    return best


# ---------------------------------------------------------------------------- un-blending

def layer_models():
    models = [()]
    for n in (1, 2, 3):
        models += list(itertools.product("GRKY", repeat=n))
    return models


MODELS = layer_models()


def coverage(wiki, sprite_under):
    """Per wiki pixel: (hurt, hit) booleans, from the best-fitting stack of box fills over the sprite colour."""
    obs = premultiply(wiki)
    base = premultiply(sprite_under)
    errs = []
    for m in MODELS:
        p = base.copy()
        for c in m:
            col = np.array(COLOURS[c] + (255,), np.float32) / 255.0
            layer = np.concatenate([col[:3] * FILL_ALPHA, [FILL_ALPHA]])
            p = layer + p * (1 - FILL_ALPHA)
        errs.append(np.abs(p - obs).sum(axis=2))
    best = np.argmin(np.stack(errs), axis=0)
    hurt = np.zeros(best.shape, bool)
    hit = np.zeros(best.shape, bool)
    for i, m in enumerate(MODELS):
        sel = best == i
        if "G" in m:
            hurt |= sel
        if "R" in m:
            hit |= sel
    return hurt, hit


def sprite_in_wiki_space(name, scale, ox, oy, bx, by, shape):
    """Our sprite resampled into the wiki image's pixel grid."""
    sp = load_rgba(os.path.join(spec.SPRITES, name + ".png"))
    # wiki = (canvas - b) * scale + o  ->  canvas = (wiki - o) / scale + b
    m = np.array([[scale, 0, ox - bx * scale], [0, scale, oy - by * scale]], np.float32)
    return cv2.warpAffine(sp, m, (shape[1], shape[0]), flags=cv2.INTER_AREA if scale < 1 else cv2.INTER_LINEAR,
                          borderMode=cv2.BORDER_CONSTANT, borderValue=0)


def to_canvas(mask, scale, ox, oy, bx, by):
    """Nearest-sample a wiki-space mask onto the 256x256 canvas."""
    cy, cx = np.mgrid[0:CANVAS, 0:CANVAS]
    wx = np.round((cx + 0.5 - bx) * scale + ox - 0.5).astype(int)
    wy = np.round((cy + 0.5 - by) * scale + oy - 0.5).astype(int)
    ok = (wx >= 0) & (wy >= 0) & (wx < mask.shape[1]) & (wy < mask.shape[0])
    out = np.zeros((CANVAS, CANVAS), bool)
    out[ok] = mask[wy[ok], wx[ok]]
    return out


def clean(mask, size):
    k = np.ones((size, size), np.uint8)
    m = cv2.morphologyEx(mask.astype(np.uint8), cv2.MORPH_OPEN, k)
    return cv2.morphologyEx(m, cv2.MORPH_CLOSE, k).astype(bool)


def rectangles(mask, min_area=24, max_boxes=4):
    """Greedy cover of a mask with axis-aligned rectangles (largest all-inside rectangle first)."""
    remaining = mask.copy()
    boxes = []
    total = mask.sum()
    while remaining.sum() > max(min_area, total * 0.06) and len(boxes) < max_boxes:
        r = largest_rectangle(remaining | (mask & ~remaining) * 0, remaining)
        if r is None:
            break
        x, y, w, h = r
        if w * h < min_area:
            break
        boxes.append({"x": int(x), "y": int(y), "w": int(w), "h": int(h)})
        remaining[y:y + h, x:x + w] = False
    return boxes


def largest_rectangle(_, mask):
    """Largest rectangle inside mask (histogram method)."""
    h, w = mask.shape
    heights = np.zeros(w, int)
    best = None
    for y in range(h):
        heights = np.where(mask[y], heights + 1, 0)
        stack = []
        for x in range(w + 1):
            cur = heights[x] if x < w else 0
            start = x
            while stack and stack[-1][1] >= cur:
                sx, sh = stack.pop()
                area = sh * (x - sx)
                if sh > 0 and (best is None or area > best[0]):
                    best = (area, sx, y - sh + 1, x - sx, sh)
                start = sx
            stack.append((start, cur))
    return None if best is None else best[1:]


# ---------------------------------------------------------------------------- main

def main():
    fdir = files_dir()
    with open(WIKI_JSON, encoding="utf-8") as fh:
        wiki_moves = json.load(fh)["moves"]
    os.makedirs(CHECK_DIR, exist_ok=True)
    result = {}

    all_sprites = sorted(os.path.basename(p)[:-4] for p in glob.glob(os.path.join(spec.SPRITES, "aok[0-9]*.png")))
    jobs = []
    for name, ms in spec.NORMALS.items():
        if ms.get("isThrow") or (name in IMAGE_OVERRIDE and IMAGE_OVERRIDE[name] is None):
            continue
        anchor, version = ms["wiki"]
        wm = next(m for m in wiki_moves if m["anchor"] == anchor)
        images = [i for i in wm["images"] if os.path.exists(os.path.join(fdir, i))]
        if not images:
            print(f"{name}: no image")
            continue
        image = images[min(version, len(images) - 1)]
        thumb = image.startswith(("175px-", "171px-"))
        groups = {n[3:5] for n in ms["active"]}
        own = [n for n in all_sprites if n[3:5] in groups]
        jobs.append((name, image, thumb, own))

    body = [n for n in all_sprites if is_body(n)]
    base = 1.12   # thumbnail scale (from the clean 2C match); full-size images are twice that
    for name, image, thumb, own in jobs:
        wiki = load_rgba(os.path.join(fdir, image))
        k = 1 if thumb else 2
        scales_k = [base * f * k for f in np.arange(0.75, 1.55, 0.02)]
        best = align_iou(wiki, own, scales_k)
        print(f"{name:5s} iou {best[1]}@{best[2]:.2f}={best[0]:.3f}")
        score, sprite, scale, ox, oy, bx, by = best

        under = sprite_in_wiki_space(sprite, scale, ox, oy, bx, by, wiki.shape)
        hurt_w, hit_w = coverage(wiki, under)
        hurt_c = clean(to_canvas(hurt_w, scale, ox, oy, bx, by), 3)
        hit_c = clean(to_canvas(hit_w, scale, ox, oy, bx, by), 3)
        hurt_boxes = rectangles(hurt_c)
        hit_boxes = rectangles(hit_c, max_boxes=2)
        result[name] = {"image": image, "sprite": sprite, "scale": round(scale, 3), "score": round(score, 3),
                        "inMappedGroup": sprite in own, "hurtboxes": hurt_boxes, "hitboxes": hit_boxes}
        print(f"{name:5s} {image:28s} sprite={sprite} scale={scale:.2f} ncc={score:.3f} "
              f"hurt={len(hurt_boxes)} hit={len(hit_boxes)}")
        save_check(name, wiki, sprite, hurt_boxes, hit_boxes, scale, ox, oy, bx, by)

    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(result, fh, indent=1)
    print("wrote", OUT)


def save_check(name, wiki, sprite, hurt, hit, scale, ox, oy, bx, by):
    from PIL import ImageDraw
    sp = Image.open(os.path.join(spec.SPRITES, sprite + ".png")).convert("RGBA")
    bg = Image.new("RGBA", sp.size, (40, 40, 48, 255))
    bg.alpha_composite(sp)
    d = ImageDraw.Draw(bg)
    for b in hurt:
        d.rectangle([b["x"], b["y"], b["x"] + b["w"] - 1, b["y"] + b["h"] - 1], outline=(0, 255, 0, 255))
    for b in hit:
        d.rectangle([b["x"], b["y"], b["x"] + b["w"] - 1, b["y"] + b["h"] - 1], outline=(255, 40, 40, 255))
    # Wiki image with our aligned sprite outline in magenta, to judge the alignment.
    under = sprite_in_wiki_space(sprite, scale, ox, oy, bx, by, wiki.shape)
    wa = (wiki * 255).astype(np.uint8)
    edge = cv2.Canny((under[..., 3] * 255).astype(np.uint8), 50, 150) > 0
    wa[edge] = (255, 0, 255, 255)
    w = Image.fromarray(wa)
    sheet = Image.new("RGBA", (w.width + bg.width + 8, max(w.height, bg.height)), (255, 255, 255, 255))
    sheet.alpha_composite(w, (0, 0))
    sheet.alpha_composite(bg, (w.width + 8, 0))
    sheet.save(os.path.join(CHECK_DIR, f"{name.replace('.', '').replace('[', '(').replace(']', ')')}.png"))


if __name__ == "__main__":
    main()
