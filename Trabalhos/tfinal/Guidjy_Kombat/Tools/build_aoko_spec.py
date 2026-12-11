"""Builds Assets/Characters/Aoko/Data/aoko_spec.json, which Tools > Guidjy Kombat > Import Aoko Data turns
into FrameSequence / MoveData / CharacterData assets.

Inputs
  * the move data parsed from the saved Mizuumi wiki page (Tools/wiki_moves.py -> Tools/out/aoko_moves.json)
  * the sprite mapping below (which sprite group/frames each animation and normal uses)
  * the sprites themselves, to generate hurtboxes and hitboxes automatically

Boxes are in sprite-canvas pixels (x right, y down, top-left origin), facing right. They are generated from
the sprite alpha:
  * hurtboxes: an upper-body and a lower-body box around the opaque pixels (hair excluded by colour);
  * hitboxes (active frames): the opaque pixels that stick out in front of a reference pose (idle, crouch or
    jump silhouette, slightly dilated), plus a small margin. If nothing sticks out, the front of the body.
They are a starting point: fix them in Tools > Guidjy Kombat > Box Editor (edited assets aren't overwritten).

Usage:  python -I Tools/build_aoko_spec.py
"""
import json
import os
import re
import sys

import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPRITES = os.path.join(ROOT, "Assets", "Characters", "Aoko", "Assets", "Sprites")
WIKI = os.path.join(ROOT, "Tools", "out", "aoko_moves.json")
OUT = os.path.join(ROOT, "Assets", "Characters", "Aoko", "Data", "aoko_spec.json")

# Enum values as the C# side serializes them.
LIGHT, MEDIUM, HEAVY = 1, 2, 4
STAND, CROUCH, AIR = 0, 1, 2
MID, LOW, HIGH, UNBLOCKABLE = 0, 1, 2, 3

CANVAS = 256
ALPHA_MIN = 40


def frames(group, *ranges):
    """frames(48, (0, 4)) -> ['aok4800', ..., 'aok4804']; ints are single frames."""
    out = []
    for r in ranges:
        lo, hi = (r, r) if isinstance(r, int) else r
        step = 1 if hi >= lo else -1
        out += [f"aok{group:02d}{i:02d}" for i in range(lo, hi + step, step)]
    return out


# ---------------------------------------------------------------------------- sprite mapping

# name -> (AnimationSet field, sprites, ticks per frame, loop, loopFrom)
ANIMATIONS = {
    "Idle":           ("idle",           frames(0, (0, 15)),         6, True, 0),
    "WalkForward":    ("walkForward",    frames(26, (0, 9)),         5, True, 3),
    "WalkBack":       ("walkBack",       frames(27, (0, 9)),         5, True, 3),
    "CrouchDown":     ("crouchDown",     frames(19, (0, 2)),         2, False, 0),
    "Crouch":         ("crouch",         frames(4, (0, 4)),          8, True, 0),
    "StandUp":        ("standUp",        frames(19, (2, 0)),         2, False, 0),
    "PreJump":        ("preJump",        frames(17, (1, 2)),         2, False, 0),
    "JumpRise":       ("jumpRise",       frames(17, (4, 7)),         4, False, 0),
    "JumpFall":       ("jumpFall",       frames(17, (8, 14)),        4, False, 0),
    "AirJump":        ("airJump",        frames(81, (0, 6)),         3, False, 0),
    "Landing":        ("landing",        frames(17, (15, 17)),       1, False, 0),
    "Run":            ("run",            frames(13, (0, 9)),         3, True, 4),
    "RunBrake":       ("runBrake",       frames(13, (10, 17)),       1, False, 0),
    "Backdash":       ("backdash",       frames(14, (0, 12)),        [2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1], False, 0),
    "AirDashForward": ("airDashForward", frames(31, (0, 5)),         2, False, 0),
    "AirDashBack":    ("airDashBack",    frames(85, (0, 3)),         3, False, 0),
    "GuardStand":     ("guardStand",     frames(86, (0, 3)),         2, False, 0),
    "GuardCrouch":    ("guardCrouch",    frames(87, (0, 3)),         2, False, 0),
    "GuardAir":       ("guardAir",       frames(20, (0, 1)),         3, False, 0),
    "HitHigh":        ("hitHigh",        frames(21, (0, 7)),         2, False, 0),
    "HitLow":         ("hitLow",         frames(22, (0, 7)),         2, False, 0),
    "HitCrouch":      ("hitCrouch",      frames(23, (0, 7)),         2, False, 0),
    "AirHit":         ("airHit",         frames(24, (7, 12)),        3, False, 0),
    "Knockdown":      ("knockdown",      frames(24, (13, 16)),       4, False, 0),
    "Wakeup":         ("wakeup",         frames(25, (0, 6)),         3, False, 0),
}

# Reference pose per stance, used to find the attacking limb.
REFERENCE = {STAND: "aok0000", CROUCH: "aok0400", AIR: "aok1706"}

# name -> sprite phases and input. Ticks come from the wiki frame data.
#   wiki: (anchor, version index)
#   startup / active / recovery: sprite lists
#   velocity: {phase: vx} forward speed (units/s) while in that phase
NORMALS = {
    "5A": dict(wiki=("5A", 0), button=LIGHT, stance=STAND,
               startup=frames(48, 0), active=frames(48, 1, 2), recovery=frames(48, 3, 4)),
    "5B": dict(wiki=("5B", 0), button=MEDIUM, stance=STAND,
               startup=frames(1, 0, 1), active=frames(1, 2, 3), recovery=frames(1, 4, 5)),
    "5C": dict(wiki=("5C", 0), button=HEAVY, stance=STAND,
               startup=frames(3, (0, 3)), active=frames(3, (4, 6)), recovery=frames(3, (7, 10))),
    "2A": dict(wiki=("2A", 0), button=LIGHT, stance=CROUCH,
               startup=frames(44, 0), active=frames(44, 1), recovery=frames(44, 2, 3)),
    "2B": dict(wiki=("2B", 0), button=MEDIUM, stance=CROUCH,
               startup=frames(47, 0), active=frames(47, (1, 3)), recovery=frames(47, (4, 6))),
    "2C": dict(wiki=("2C", 0), button=HEAVY, stance=CROUCH,
               startup=frames(6, (0, 3)), active=frames(6, (4, 6)), recovery=frames(6, (7, 9)),
               velocity={"startup": 3.0}, knockdown=True, launch=(1.5, 5.5)),
    "3C": dict(wiki=("3C", 0), button=HEAVY, stance=CROUCH, commandDir=3,
               startup=frames(40, (0, 3)), active=frames(40, 4, 5), recovery=frames(40, (6, 10)),
               velocity={"startup": 2.0}, launch=(1.5, 12.5)),
    "4C": dict(wiki=("4C", 0), button=HEAVY, stance=STAND, commandDir=4,
               startup=frames(43, (0, 3)), active=frames(43, 4), recovery=frames(43, (5, 9)),
               charged="4[C]", chargeHold=10),
    "4[C]": dict(wiki=("4C", 1), button=HEAVY, stance=STAND, commandDir=4,
                 startup=frames(43, 0, 1, 2, (10, 14)), active=frames(43, 15), recovery=frames(43, (16, 18))),
    "j.A": dict(wiki=("j.A", 0), button=LIGHT, stance=AIR,
                startup=frames(7, 0, 1), active=frames(7, (2, 4)), recovery=frames(7, 5, 6)),
    "j.B": dict(wiki=("j.B", 0), button=MEDIUM, stance=AIR,
                startup=frames(8, 0, 1), active=frames(8, 2), recovery=frames(8, (3, 7))),
    "j.C": dict(wiki=("j.C", 0), button=HEAVY, stance=AIR,
                startup=frames(46, 0, 1), active=frames(46, (2, 4)), recovery=frames(46, 5, 6)),
    "Throw": dict(wiki=("Ground_Throw", 0), button=HEAVY, stance=STAND, isThrow=True,
                  startup=frames(70, 0), active=frames(70, 1), recovery=frames(70, (2, 17)),
                  launch=(1.5, 11.0), knockdown=True),
    "AirThrow": dict(wiki=("Air_Throw", 0), button=HEAVY, stance=AIR, isThrow=True,
                     startup=frames(71, 0), active=frames(71, 1), recovery=frames(71, (2, 8)),
                     launch=(0.5, -10.0), knockdown=True),
}

HITSTOP = {LIGHT: 7, MEDIUM: 9, HEAVY: 11}
PUSHBACK = {LIGHT: 4.5, MEDIUM: 5.5, HEAVY: 6.5}
AIR_BLOCKSTUN = {LIGHT: 12, MEDIUM: 15, HEAVY: 18}
CHAIN_LEVEL = {LIGHT: 1, MEDIUM: 2, HEAVY: 3}
AIR_RECOVERY_TICKS_PER_FRAME = 3

# ---------------------------------------------------------------------------- sprite analysis

_cache = {}


def body_mask(name):
    """Opaque pixels, hair (dark red) excluded. bool[256, 256], [y, x]."""
    if name in _cache:
        return _cache[name]
    img = np.asarray(Image.open(os.path.join(SPRITES, name + ".png")).convert("RGBA")).astype(int)
    r, g, b, a = img[..., 0], img[..., 1], img[..., 2], img[..., 3]
    hair = (r > 90) & (g < 30) & (b < 30)
    mask = (a > ALPHA_MIN) & ~hair
    _cache[name] = mask
    return mask


def bbox(mask):
    ys, xs = np.nonzero(mask)
    if len(xs) == 0:
        return None
    return int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1


def box(l, t, r, b):
    return {"x": int(l), "y": int(t), "w": int(max(1, r - l)), "h": int(max(1, b - t))}


def hurtboxes(name):
    mask = body_mask(name)
    bb = bbox(mask)
    if bb is None:
        return []
    l, t, r, b = bb
    split = t + int((b - t) * 0.45)
    out = []
    for band in ((t, split), (split, b)):
        sub = np.zeros_like(mask)
        sub[band[0]:band[1]] = mask[band[0]:band[1]]
        sb = bbox(sub)
        if sb is None:
            continue
        sl, st, sr, sbm = sb
        # Shrink a little so the boxes hug the body rather than stray pixels.
        out.append(box(sl + 2, st + 1, sr - 2, sbm - 1))
    return out


def dilated(name, size=9):
    img = Image.fromarray((body_mask(name) * 255).astype(np.uint8))
    return np.asarray(img.filter(ImageFilter.MaxFilter(size))) > 0


def hitbox(name, stance):
    mask = body_mask(name)
    ref = dilated(REFERENCE[stance])
    extra = mask & ~ref
    extra[:, : CANVAS // 2 + 6] = False   # only what sticks out in front
    if extra.sum() >= 30:
        # Keep the tip of the limb: the front-most 30 px of what sticks out.
        r = bbox(extra)[2]
        extra[:, : max(0, r - 30)] = False
        l, t, r, b = bbox(extra)
        return [box(l - 3, t - 3, r + 3, b + 3)]
    # Fallback: the front 24 px of the body, middle height.
    bb = bbox(mask)
    if bb is None:
        return []
    l, t, r, b = bb
    h = b - t
    return [box(r - 24, t + h * 0.25, r + 4, t + h * 0.6)]


# ---------------------------------------------------------------------------- wiki parsing

def first_int(text, default=None):
    m = re.search(r"-?\d+", text or "")
    return int(m.group()) if m else default


def proration(text):
    m = re.search(r"(\d+)\s*%", text or "")
    return int(m.group(1)) / 100 if m else 1.0


def guard(text):
    # Only the leading guard letters count: "L (whiffs vs air)" is a low, not a mid.
    m = re.match(r"\s*([LHAU]+)", (text or "").upper())
    t = m.group(1) if m else ""
    air = "A" in t
    if t.startswith("U"):
        return UNBLOCKABLE, False
    if "L" in t and "H" in t:
        return MID, air
    if "L" in t:
        return LOW, air
    if "H" in t:
        return HIGH, air
    return MID, air


def cancels(text):
    tokens = [s.strip() for s in (text or "").split(",")]
    plain = {re.sub(r"[-()\s]", "", s) for s in tokens}
    return dict(
        normalCancel="N" in plain,
        selfChain="SE" in plain,
        whiffCancel=any(s.startswith("-N-") or s.startswith("-SE-") for s in tokens),
        jumpCancelOnHit="J" in plain,
        specialCancel="SP" in plain,
    )


def spread(sprites, total):
    """Ticks per sprite so that they sum to total (dropping sprites if there are more sprites than ticks)."""
    if total <= 0:
        return []
    if len(sprites) > total:
        idx = [round(i * (len(sprites) - 1) / max(1, total - 1)) for i in range(total)]
        sprites = [sprites[i] for i in idx]
    base, extra = divmod(total, len(sprites))
    return [(s, base + (1 if i < extra else 0)) for i, s in enumerate(sprites)]


# ---------------------------------------------------------------------------- building

def frame(sprite, ticks, stance=None, hit_index=-1, vx=None):
    f = {
        "sprite": sprite,
        "ticks": ticks,
        "hurtboxes": hurtboxes(sprite),
        "hitboxes": hitbox(sprite, stance) if hit_index >= 0 and stance is not None else [],
        "hitIndex": hit_index,
        "setVelocityX": vx is not None,
        "velocityX": vx if vx is not None else 0.0,
        "strikeInvuln": False,
        "throwInvuln": False,
    }
    return f


def build_animation(name, spec):
    slot, sprites, ticks, loop, loop_from = spec
    per = ticks if isinstance(ticks, list) else [ticks] * len(sprites)
    return {
        "name": name,
        "slot": slot,
        "loop": loop,
        "loopFrom": loop_from,
        "frames": [frame(s, t) for s, t in zip(sprites, per)],
    }


def build_move(name, spec, wiki_moves):
    anchor, version = spec["wiki"]
    wm = next(m for m in wiki_moves if m["anchor"] == anchor)
    v = wm["versions"][version]
    button, stance = spec["button"], spec["stance"]
    is_throw = spec.get("isThrow", False)

    first_active = first_int(v["firstActive"])
    active = first_int(v["active"], 1)
    rec_text = v["recovery"] or ""
    until_landing = "Until Landing" in rec_text
    landing_m = re.search(r"Until Landing\s*\+\s*(\d+)", rec_text)
    landing_recovery = int(landing_m.group(1)) if landing_m else -1
    if until_landing and not rec_text.strip().startswith("Until"):
        # "10, Until Landing+0": 10 ticks of recovery, then free in the air.
        recovery = first_int(rec_text, 10)
        until_landing = False
    elif until_landing:
        recovery = len(spec["recovery"]) * AIR_RECOVERY_TICKS_PER_FRAME
    else:
        recovery = first_int(rec_text, 10)
    adv = first_int(v["frameAdv"])

    g, air_guard = guard(v["guard"])
    if is_throw:
        g, air_guard = UNBLOCKABLE, False

    # Blockstun so that the wiki's advantage holds: attacker recovers (active + recovery) ticks after the
    # first active frame; the defender after blockstun ticks.
    if adv is not None:
        blockstun = max(1, active + recovery + adv)
    else:
        blockstun = AIR_BLOCKSTUN[button]
    hitstun = blockstun + 4

    launch = spec.get("launch", (0.0, 0.0))
    hit = {
        "damage": first_int(v["damage"], 500),
        "guard": g,
        "airGuardable": air_guard,
        "hitstop": 12 if is_throw else HITSTOP[button],
        "hitstun": hitstun,
        "blockstun": blockstun,
        "pushback": PUSHBACK[button],
        "launch": {"x": launch[0], "y": launch[1]},
        "knockdown": spec.get("knockdown", False),
        "proration": proration(v["proration"]),
    }

    velocity = spec.get("velocity", {})
    wiki_box = WIKI_BOXES.get(name)
    if wiki_box and (wiki_box["score"] < MIN_BOX_SCORE or not wiki_box["inMappedGroup"]):
        wiki_box = None
    if wiki_box:   # drop slivers left over from the box outlines
        wiki_box = {**wiki_box, **{k: [b for b in wiki_box[k] if min(b["w"], b["h"]) >= 4]
                                   for k in ("hitboxes", "hurtboxes")}}
    out_frames = []
    for phase, sprites, ticks, hit_index in (
        ("startup", spec["startup"], first_active - 1, -1),
        ("active", spec["active"], active, 0),
        ("recovery", spec["recovery"], recovery, -1),
    ):
        for s, t in spread(sprites, ticks):
            f = frame(s, t, stance, hit_index, velocity.get(phase))
            if is_throw and hit_index >= 0:
                f["hitboxes"] = []   # throws use a range check, not boxes
            elif hit_index >= 0 and wiki_box:
                # Boxes read from the wiki's hitbox image: its hitboxes on every active frame, and its hurtboxes
                # on the frame the image shows.
                f["hitboxes"] = wiki_box["hitboxes"] or f["hitboxes"]
                if s == wiki_box["sprite"]:
                    f["hurtboxes"] = wiki_box["hurtboxes"] or f["hurtboxes"]
            out_frames.append(f)

    c = cancels(v["cancel"]) if not is_throw else dict(
        normalCancel=False, selfChain=False, whiffCancel=False, jumpCancelOnHit=False, specialCancel=False)

    move = {
        "name": name,
        "displayName": "4C (charged)" if name == "4[C]" else name,
        "button": button,
        "stance": stance,
        "commandDir": spec.get("commandDir", 0),
        "isThrow": is_throw,
        "hits": [hit],
        "chainLevel": CHAIN_LEVEL[button],
        **c,
        "recoveryUntilLanding": until_landing,
        "landingRecovery": landing_recovery if until_landing else -1,
        "chargedVersion": spec.get("charged", ""),
        "chargeHoldTicks": spec.get("chargeHold", 0),
        "wikiFirstActive": v["firstActive"],
        "wikiActive": v["active"],
        "wikiRecovery": v["recovery"],
        "wikiAdvantage": v["frameAdv"],
        "wikiCancel": v["cancel"],
        "wikiGuard": v["guard"],
        "notes": (wm.get("description") or "")[:400],
        "loop": False,
        "loopFrom": 0,
        "frames": out_frames,
    }
    return move


# Boxes extracted from the wiki images by wiki_boxes.py; only alignments with a silhouette IoU this high are used
# (the rest show a pose that doesn't match our sprites closely enough, so their boxes keep being generated).
BOXES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "out", "aoko_boxes.json")
MIN_BOX_SCORE = 0.85
WIKI_BOXES = {}


def main():
    if os.path.exists(BOXES):
        with open(BOXES, encoding="utf-8") as fh:
            WIKI_BOXES.update(json.load(fh))
        print("wiki boxes used for:", sorted(k for k, v in WIKI_BOXES.items()
                                             if v["score"] >= MIN_BOX_SCORE and v["inMappedGroup"]))
    with open(WIKI, encoding="utf-8") as fh:
        wiki = json.load(fh)
    spec = {
        "displayName": "Aoko",
        "maxHealth": 11400,
        "throwRange": 1.3,
        "knockdownTicks": 30,
        "animations": [build_animation(n, s) for n, s in ANIMATIONS.items()],
        "moves": [build_move(n, s, wiki["moves"]) for n, s in NORMALS.items()],
    }
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(spec, fh, indent=1)

    for m in spec["moves"]:
        ticks = [f["ticks"] for f in m["frames"]]
        fa = next((i for i, f in enumerate(m["frames"]) if f["hitIndex"] >= 0), None)
        start = sum(ticks[:fa]) if fa is not None else -1
        h = m["hits"][0]
        print(f"{m['name']:9s} total={sum(ticks):3d} firstActiveTick={start:3d} (wiki {m['wikiFirstActive']}) "
              f"dmg={h['damage']} guard={h['guard']} bs={h['blockstun']} hs={h['hitstun']} "
              f"cancel N={m['normalCancel']} SE={m['selfChain']} wh={m['whiffCancel']} J={m['jumpCancelOnHit']} "
              f"hitbox={m['frames'][fa]['hitboxes'] if fa is not None else None}")
    print("wrote", OUT)


if __name__ == "__main__":
    sys.exit(main())
