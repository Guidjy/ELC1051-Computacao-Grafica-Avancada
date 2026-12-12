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
# 3C: the wiki's box starts 40 px ahead of her pivot, past a point-blank opponent's hurtbox (the pushbox
# keeps them ~28 px apart), so the arm box reaches back to her chest. The fist box is the wiki's.
LAUNCHER_BOX = [{"x": 138, "y": 145, "w": 57, "h": 47}, {"x": 185, "y": 109, "w": 10, "h": 36}]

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
               velocity={"startup": 2.0}, launch=(0.8, 10.5), hitbox=LAUNCHER_BOX),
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
        # Wiki legend: "-X-" = cancelable on whiff, "(X)" = only on hit, plain = on hit or block.
        whiffCancel=any(re.match(r"-\w+-", s) for s in tokens),
        jumpCancelOnHit="J" in plain,
        specialCancel="SP" in plain,
        exCancel="EX" in plain,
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
        "setVelocityY": False,
        "velocityY": 0.0,
        "spawn": -1,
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
        "meterGain": round((split_values(v.get("circuit")) or [-1.0])[0], 2),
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
            if hit_index >= 0 and not is_throw and spec.get("hitbox"):
                f["hitboxes"] = spec["hitbox"]
            out_frames.append(f)

    c = cancels(v["cancel"]) if not is_throw else dict(
        normalCancel=False, selfChain=False, whiffCancel=False, jumpCancelOnHit=False, specialCancel=False,
        exCancel=False)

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


# ============================================================================ specials and projectiles
#
# Specials are built tick by tick from the wiki frame data: startup sprites over (first active - 1) ticks, the
# active sprites over the active segments ("2, 2, 5" = three hits; "1 (10) 8" = a hit, a 10-tick gap, a hit), then
# recovery. "a+b" startups are superflash moves: the flash starts on tick a-1 and the first active tick is a+b-1.
# Moves that throw a projectile have no hitboxes of their own; the frame on their first active tick spawns it.
#
# Projectiles use effect sprites, mostly from "effects (MBAA PS2)". Those are drawn at their own scale (the wiki's
# screenshots show the PS2 effects at about half the character's pixel size), so each projectile has a scale, and
# spawn offsets are computed from where the effect's visible content should end up relative to Aoko.

NORMAL_KIND, SPECIAL, EX, ARC_DRIVE = 0, 1, 2, 3
QCF, QCB, DP, RDP, HCF, HCB, DD = 3, 4, 5, 6, 7, 8, 9
METER = dict(maxMeter=300, exCost=50, arcDriveCost=100, defaultHitGain=4.0, attackerBlockedFactor=0.5,
             defenderHitFactor=0.4, defenderBlockFactor=0.25, walkForwardPerTick=0.1)
COST = {SPECIAL: 0, EX: METER["exCost"], ARC_DRIVE: METER["arcDriveCost"]}
FLASH = {EX: 12, ARC_DRIVE: 30}
EFFECTS = "effects (MBAA PS2)"
FLOOR = -92        # Aoko's feet, in canvas px above her pivot (y up)
CHEST = -28        # hand / chest height for shots

# The Arc Drive's table isn't parsed by wiki_moves.py (it skips the Arc Drive sections); values from the page.
ARC_DRIVE_WIKI = {"damage": "500, 600*6, 500, 600*6 (3344)", "proration": "50% (O)", "cancel": "-", "guard": "LHA",
                  "firstActive": "9+5", "active": "28 (39) 28", "recovery": "58", "frameAdv": "-27",
                  "circuit": "-", "invuln": "Full 1-73"}


def fx(group, *ranges):
    return [f"{EFFECTS}/{s}" for s in frames(group, *ranges)]


_alpha = {}


def alpha_mask(name):
    if name not in _alpha:
        img = np.asarray(Image.open(os.path.join(SPRITES, name + ".png")).convert("RGBA"))
        _alpha[name] = img[..., 3] > ALPHA_MIN
    return _alpha[name]


def place(sprite, x, y, scale=2.0, left=False, bottom=False):
    """Spawn offset (Aoko canvas px from her pivot, x forward, y up) for a projectile drawn with `sprite` at
    `scale`, such that its visible content's centre (or left edge / bottom) lands at (x, y)."""
    m = alpha_mask(sprite)
    h, w = m.shape
    l, t, r, b = bbox(m)
    cx = l if left else (l + r) / 2
    cy = b if bottom else (t + b) / 2
    k = scale / 2.0            # effect px -> Aoko canvas px (Aoko's prefab scale is 2)
    return {"x": round(x - (cx - w / 2) * k, 1), "y": round(y + (cy - h / 2) * k, 1)}


def effect_hitbox(name, shrink=0.15, front=1.0):
    """The sprite's visible content shrunk by `shrink`, keeping only the front `front` fraction of its width."""
    bb = bbox(alpha_mask(name))
    if bb is None:
        return []
    l, t, r, b = bb
    w, h = r - l, b - t
    l, t, r, b = l + w * shrink / 2, t + h * shrink / 2, r - w * shrink / 2, b - h * shrink / 2
    l = max(l, r - (r - l) * front)
    return [box(l, t, r, b)]


def split_values(text):
    """'400*3, 700 (1796)' -> [400, 400, 400, 700]; '3.6%*3, 6.3% (17.1%)' -> [3.6, 3.6, 3.6, 6.3]."""
    text = re.sub(r"\([^)]*\)", "", text or "")
    out = []
    for tok in text.split(","):
        m = re.search(r"(-?\d+(?:\.\d+)?)\s*%?\s*(?:\*\s*(\d+))?", tok)
        if m:
            out += [float(m.group(1))] * int(m.group(2) or 1)
    return out


def at(values, i, default):
    return values[i] if i < len(values) else (values[-1] if values and default is None else default)


def wiki_hits(v, count=None, first=0, hitstop=8, blockstun=16, hitstun=None, pushback=4.0, launch=(0.0, 0.0),
              knockdown=False, last=None):
    """HitData dicts for hits first..first+count-1 of a wiki version. Proration only applies to the hits it's listed
    for (a lone "50% (O)" is the first hit's); a single Circuit value for several hits is split between them."""
    damages = [int(d) for d in split_values(v["damage"])] or [500]
    count = count or len(damages) - first
    pror = split_values(v["proration"])
    gains = split_values(v["circuit"])
    if any(g < 0 for g in gains):
        gains = []          # "-100.0%" is the EX cost, not a gain
    if len(gains) == 1 and len(damages) > 1:
        gains = [gains[0] / len(damages)] * len(damages)
    guards = [s.strip() for s in (v["guard"] or "").split(",")]
    hits = []
    for n in range(first, first + count):
        g, air = guard(at(guards, n, None))
        hits.append({
            "damage": at(damages, n, None),
            "guard": g,
            "airGuardable": air,
            "hitstop": hitstop,
            "hitstun": hitstun if hitstun is not None else blockstun + 4,
            "blockstun": blockstun,
            "pushback": pushback,
            "launch": {"x": launch[0], "y": launch[1]},
            "knockdown": knockdown,
            "proration": at(pror, n, 100.0) / 100,
            "meterGain": round(at(gains, n, -1.0), 2),
        })
    if last:
        hits[-1].update(last)
    return hits


def startup_ticks(text):
    """'13' -> (12, -1); '2+14' -> (15, 1): ticks before the first active tick, and the superflash tick."""
    m = re.match(r"\s*(\d+)\s*\+\s*(\d+)", text or "")
    if m:
        a, b = int(m.group(1)), int(m.group(2))
        return a + b - 1, a - 1
    return first_int(text) - 1, -1


def active_segments(text):
    """'2, 2, 5' -> [(2, 0), (2, 1), (5, 2)]; '1 (10) 8' -> [(1, 0), (10, -1), (8, 1)]; 'X' -> []."""
    segs, n = [], 0
    for tok in re.findall(r"\(\d+\)|\d+", text or ""):
        if tok.startswith("("):
            segs.append((int(tok[1:-1]), -1))
        else:
            segs.append((int(tok), n))
            n += 1
    return segs


def invuln_range(text):
    """'Full 1-11' -> (0, 11, strike, throw) in ticks [lo, hi). Partial invulnerabilities (High, Low) -> None."""
    m = re.match(r"\s*(Full|Strike|Throw)\s+(\d+)\s*-\s*(\d+)", text or "")
    if not m:
        return None
    kind = m.group(1)
    return int(m.group(2)) - 1, int(m.group(3)), kind in ("Full", "Strike"), kind in ("Full", "Throw")


def S(projectile, offset, at=0, count=1, interval=0, step=(0, 0)):
    """A spawn: `at` is in ticks from the move's first active tick."""
    return dict(projectile=projectile, offset=offset, at=at, count=count, interval=interval,
                step={"x": step[0], "y": step[1]})


# Spawn offsets need the effect sprites and scales, so the tables refer to these.
SHOT, BEAM_236, CIRCLE = fx(51, 85)[0], fx(51, 68)[0], fx(55, 70)[0]
PILLAR, FLAME, ART_ORB, ARC = fx(52, 53)[0], fx(621, 76)[0], fx(621, 95)[0], fx(621, 35)[0]
# The Moonsault's rising kick sweeps up in front of her; the generated box only covers the foot at its peak.
MOONSAULT_BOX = [box(124, 108, 186, 205)]
# The sweep frames draw her well ahead of her pivot; the box covers the whole extended leg, not just the toe.
SWEEP_BOX = [box(150, 186, 234, 218)]
SHOT_SCALE, PILLAR_SCALE, FLAME_SCALE, ART_SCALE, ARC_SCALE, CIRCLE_SCALE = 1.0, 3.5, 1.3, 1.2, 3.0, 1.5

# name -> wiki version, input, sprites and extras.
#   startup / active / recovery: sprite lists (for projectile moves, `active` is the throwing pose, shown for
#     activeTicks ticks at the start of the recovery)
#   spawns: S(...) list; vy: [(ticks from first active, velocity y)]; velocity: {phase: vx}
SPECIALS = {
    # ---- 236X Magic Draw (fireball)
    "236A": dict(wiki=("236X", 0), motion=QCF, button=LIGHT, stance=STAND,
                 startup=frames(51, (0, 3)), active=frames(51, 4, 5), recovery=frames(51, 6, 7),
                 spawns=[S("Shot A", place(SHOT, 35, CHEST, SHOT_SCALE, left=True))],
                 charged="236[A]", chargeHold=10),
    "236[A]": dict(wiki=("236X", 1), motion=QCF, button=LIGHT, stance=STAND,
                   startup=frames(51, (0, 3)), active=frames(51, 4, 5), recovery=frames(51, 6, 7),
                   spawns=[S("Charged Beam", place(BEAM_236, 35, CHEST, SHOT_SCALE, left=True), at=-4)]),
    "236B": dict(wiki=("236X", 2), motion=QCF, button=MEDIUM, stance=STAND,
                 startup=frames(51, (0, 3)), active=frames(51, 4, 5), recovery=frames(51, 6, 7),
                 spawns=[S("Shot B", place(SHOT, 35, CHEST, SHOT_SCALE, left=True))]),
    "236C": dict(wiki=("236X", 3), motion=QCF, button=HEAVY, stance=STAND, kind=EX, fallback="236B",
                 startup=frames(55, (0, 4)), active=frames(55, 5, 6), recovery=frames(55, (7, 12)),
                 spawns=[S("Magic Circle", place(CIRCLE, 70, CHEST, CIRCLE_SCALE))]),
    # ---- 623X Moonsault
    "623A": dict(wiki=("623X", 0), motion=DP, button=LIGHT, stance=STAND, continueOnLanding=True,
                 startup=frames(42, (0, 3)), active=frames(42, 4, 5), recovery=frames(42, (6, 9)),
                 vy=[(0, 10.0)], velocity={"active": 2.5, "recovery": 1.0}, launch=(1.5, 10.0), knockdown=True,
                 hitbox=MOONSAULT_BOX),
    "623B": dict(wiki=("623X", 1), motion=DP, button=MEDIUM, stance=STAND, continueOnLanding=True,
                 startup=frames(42, (0, 3)), active=frames(42, 4, 5), recovery=frames(42, (6, 9)),
                 vy=[(0, 11.5)], velocity={"active": 2.5, "recovery": 1.0}, launch=(1.5, 11.0), knockdown=True,
                 hitbox=MOONSAULT_BOX),
    "623C": dict(wiki=("623X", 2), motion=DP, button=HEAVY, stance=STAND, kind=EX, fallback="623B",
                 continueOnLanding=True,
                 startup=frames(61, (0, 2)), active=frames(61, (3, 16)), recovery=frames(61, (17, 19)),
                 vy=[(0, 12.5)], velocity={"active": 2.0, "recovery": 1.0}, launch=(1.5, 12.0), knockdown=True,
                 hitbox=MOONSAULT_BOX),
    "j.623A": dict(wiki=("j.623X", 0), motion=DP, button=LIGHT, stance=AIR,
                   startup=frames(42, (0, 3)), active=frames(42, 4, 5), recovery=frames(42, (6, 9)),
                   vy=[(0, 7.0)], velocity={"active": 2.0}, launch=(1.5, 9.0), knockdown=True,
                   hitbox=MOONSAULT_BOX),
    "j.623B": dict(wiki=("j.623X", 1), motion=DP, button=MEDIUM, stance=AIR,
                   startup=frames(42, (0, 3)), active=frames(42, 4, 5), recovery=frames(42, (6, 9)),
                   vy=[(0, 8.0)], velocity={"active": 2.0}, launch=(1.5, 10.0), knockdown=True,
                   hitbox=MOONSAULT_BOX),
    "j.623C": dict(wiki=("j.623X", 2), motion=DP, button=HEAVY, stance=AIR, kind=EX, fallback="j.623B",
                   startup=frames(61, (0, 2)), active=frames(61, (3, 16)), recovery=frames(61, (17, 19)),
                   vy=[(0, 9.0)], velocity={"active": 2.0}, launch=(1.5, 11.0), knockdown=True,
                   hitbox=MOONSAULT_BOX),
    # ---- 22X Blazing Starmine (ground pillar)
    "22A": dict(wiki=("22X", 0), motion=DD, button=LIGHT, stance=STAND,
                startup=frames(52, (0, 5)), active=frames(52, 6, 7), recovery=frames(52, (8, 11)),
                spawns=[S("Pillar", place(PILLAR, 100, FLOOR, PILLAR_SCALE, bottom=True), at=-1)]),
    "22B": dict(wiki=("22X", 1), motion=DD, button=MEDIUM, stance=STAND,
                startup=frames(52, (0, 5)), active=frames(52, 6, 7), recovery=frames(52, (8, 11)),
                spawns=[S("Pillar", place(PILLAR, 190, FLOOR, PILLAR_SCALE, bottom=True), at=-1)]),
    "22C": dict(wiki=("22X", 2), motion=DD, button=HEAVY, stance=STAND, kind=EX, fallback="22B",
                startup=frames(52, (0, 5)), active=frames(52, 6, 7), recovery=frames(52, (8, 11)),
                spawns=[S("Pillar EX", place(PILLAR, 80, FLOOR, PILLAR_SCALE, bottom=True), at=-1,
                          count=5, interval=5, step=(55, 0))]),
    # ---- 63214X Floor Sweep
    "63214A": dict(wiki=("63214X", 0), motion=HCB, button=LIGHT, stance=STAND,
                   startup=frames(41, (19, 21)), active=frames(41, 22, 23), recovery=frames(41, (24, 26)),
                   velocity={"startup": 5.0, "active": 3.0}, launch=(1.0, 4.0), knockdown=True,
                   hitbox={0: SWEEP_BOX}),
    "63214B": dict(wiki=("63214X", 1), motion=HCB, button=MEDIUM, stance=STAND,
                   startup=frames(41, (19, 21)), active=frames(41, 22, 23), recovery=frames(41, (24, 26)),
                   velocity={"startup": 4.0, "active": 3.0}, launch=(1.0, 4.0), knockdown=True,
                   hitbox={0: SWEEP_BOX}),
    "63214C": dict(wiki=("63214X", 2), motion=HCB, button=HEAVY, stance=STAND, kind=EX, fallback="63214B",
                   continueOnLanding=True,
                   startup=frames(41, (19, 21)), active=frames(41, 22, 23, (42, 49), 56, 57),
                   recovery=frames(41, (50, 54)),
                   vy=[(1, 9.0), (23, -12.0)], velocity={"startup": 5.0, "active": 2.0},
                   hitLaunch=[(0.5, 9.0), (1.0, 6.0), (1.0, -8.0)], knockdownLast=True,
                   hitbox={0: SWEEP_BOX}),
    # ---- 214X Floating Starmine (orb)
    "214A": dict(wiki=("214X", 0), motion=QCB, button=LIGHT, stance=STAND,
                 startup=frames(50, (0, 2)), active=frames(50, 3, 4), recovery=frames(50, (5, 7)),
                 spawns=[S("Orb A", place("aok5465", 70, CHEST))]),
    "214B": dict(wiki=("214X", 0), motion=QCB, button=MEDIUM, stance=STAND,
                 startup=frames(50, (0, 2)), active=frames(50, 3, 4), recovery=frames(50, (5, 7)),
                 spawns=[S("Orb B", place("aok5465", 140, CHEST))]),
    "214C": dict(wiki=("214X", 2), motion=QCB, button=HEAVY, stance=STAND, kind=EX, fallback="214B",
                 startup=frames(50, (0, 2)), active=frames(50, 3, 4), recovery=frames(50, (5, 7)),
                 spawns=[S("Blue Fire", place(FLAME, 70, FLOOR, FLAME_SCALE, bottom=True), at=-1,
                           count=5, interval=4, step=(55, 0))]),
    "j.214A": dict(wiki=("j.214X", 0), motion=QCB, button=LIGHT, stance=AIR,
                   startup=frames(45, (0, 2)), active=frames(45, 3, 4), recovery=frames(45, (5, 8)),
                   spawns=[S("Orb A", place("aok5465", 60, -60))]),
    "j.214B": dict(wiki=("j.214X", 0), motion=QCB, button=MEDIUM, stance=AIR,
                   startup=frames(45, (0, 2)), active=frames(45, 3, 4), recovery=frames(45, (5, 8)),
                   spawns=[S("Orb B", place("aok5465", 120, -70))]),
    "j.214C": dict(wiki=("j.214X", 4), motion=QCB, button=HEAVY, stance=AIR, kind=EX, fallback="j.214B",
                   startup=frames(45, (0, 2)), active=frames(45, 3, 4), recovery=frames(45, (5, 8)),
                   spawns=[S("Big Orb", place("aok5610", 80, -60))]),
    # ---- 421X Artillery Starmine (held orb)
    "421A": dict(wiki=("421X", 0), motion=RDP, button=LIGHT, stance=STAND,
                 startup=frames(51, (8, 10)), active=frames(51, (11, 13)), recovery=frames(51, (14, 16)),
                 spawns=[S("Artillery Orb A", place(ART_ORB, 90, 15, ART_SCALE))]),
    "421B": dict(wiki=("421X", 0), motion=RDP, button=MEDIUM, stance=STAND,
                 startup=frames(51, (8, 10)), active=frames(51, (11, 13)), recovery=frames(51, (14, 16)),
                 spawns=[S("Artillery Orb B", place(ART_ORB, 165, 30, ART_SCALE))]),
    "421C": dict(wiki=("421X", 3), motion=RDP, button=HEAVY, stance=STAND, kind=EX, fallback="421B",
                 startup=frames(51, (8, 10)), active=frames(51, (11, 13)), recovery=frames(51, (14, 16)),
                 spawns=[S("Big Artillery Orb", place("aok5610", 90, 40))]),
    # ---- 41236C Arc Drive "Severe Break": two beams; on whiff (no contact by the second) only the first
    "41236C": dict(wiki=ARC_DRIVE_WIKI, motion=HCF, button=HEAVY, stance=STAND, kind=ARC_DRIVE, fallback="236C",
                   startup=frames(60, (0, 5)), active=frames(60, (6, 19)), recovery=frames(60, (20, 24)),
                   spawns=[S("Arc Beam 1", place(ARC, 40, -30, ARC_SCALE, left=True), at=-3),
                           S("Arc Beam 2", place(ARC, 40, -30, ARC_SCALE, left=True), at=28 + 39 - 3)],
                   whiffBranch=1),
}


def projectile_specs(W):
    """name -> projectile spec. W(anchor, version) returns a wiki version."""
    def anim(sprites, ticks):
        per = ticks if isinstance(ticks, list) else [ticks] * len(sprites)
        return list(zip(sprites, per))

    shot_hits = lambda v, bs: wiki_hits(v, hitstop=8, blockstun=bs, pushback=4.0)
    ex = W("236X", 3)
    arc = ARC_DRIVE_WIKI
    return {
        "Shot A": dict(frames=anim(fx(51, (83, 89)), 3), loop=True, loopFrom=2, velocity=(9.0, 0.0),
                       lifetime=100, hits=shot_hits(W("236X", 0), 34 - 6), scale=SHOT_SCALE, front=0.45),
        "Shot B": dict(frames=anim(fx(51, (83, 89)), 3), loop=True, loopFrom=2, velocity=(5.5, 0.0),
                       lifetime=140, hits=shot_hits(W("236X", 2), 33 - 5), scale=SHOT_SCALE, front=0.45),
        "Shot EX": dict(frames=anim(fx(51, (83, 89)), 3), loop=True, loopFrom=2, velocity=(11.0, 0.0),
                        lifetime=70, hits=wiki_hits(ex, count=1, first=1, hitstop=6, blockstun=22),
                        scale=SHOT_SCALE, front=0.45),
        "Charged Beam": dict(frames=anim(fx(51, (65, 75)), [2, 2] + [3] * 7 + [2, 2]), active=(2, 8),
                             hits=wiki_hits(W("236X", 1), hitstop=5, blockstun=24, last={"blockstun": 33 + 14 - 8}),
                             maxHits=4, hitInterval=4, scale=SHOT_SCALE, strength=3),
        "Magic Circle": dict(frames=anim(fx(55, (50, 80)), 2), active=(4, 6),
                             hits=wiki_hits(ex, count=1, hitstop=4, blockstun=20),
                             child="Shot EX", childDelay=10, childInterval=7, childCount=5, childOffset=(10, 0),
                             scale=CIRCLE_SCALE, strength=2),
        "Pillar": dict(frames=anim(fx(52, (50, 59)), [1, 2, 1, 1, 1, 1, 2, 2, 2, 2]), active=(1, 5),
                       hits=wiki_hits(W("22X", 0), hitstop=4, blockstun=6 + 36 - 2 - 4), maxHits=3, hitInterval=2,
                       scale=PILLAR_SCALE, strength=2),
        "Pillar EX": dict(frames=anim(fx(52, (50, 59)), [1, 2, 2, 2, 2, 2, 2, 2, 2, 2]), active=(1, 5),
                          hits=wiki_hits(W("22X", 2), count=1, hitstop=3, blockstun=14), maxHits=4, hitInterval=2,
                          scale=PILLAR_SCALE, strength=2),
        "Orb A": orb(anim, "Orb Explosion"),
        "Orb B": orb(anim, "Orb Explosion"),
        "Orb Explosion": dict(frames=anim(frames(54, (71, 83)), 2), active=(0, 7),
                              hits=wiki_hits(W("214X", 1), hitstop=10, blockstun=20, launch=(1.5, 7.0)),
                              scale=2.6, shrink=0.05, strength=2),
        "Blue Fire": dict(frames=anim(fx(621, (72, 84)), [1] + [2] * 12), active=(1, 10),
                          hits=wiki_hits(W("214X", 2), count=1, first=1, hitstop=4, blockstun=18), maxHits=3,
                          hitInterval=5, scale=FLAME_SCALE, strength=2),
        "Big Orb": dict(frames=anim(frames(56, (0, 9)), 1), lifetime=10, detonateOnExpire=True,
                        detonateInto="Big Explosion", scale=2.0),
        "Big Explosion": dict(frames=anim(frames(56, (17, 29)), [1, 1, 1] + [2] * 10), active=(0, 2),
                              hits=wiki_hits(W("j.214X", 5), hitstop=10, blockstun=18, launch=(1.5, 7.0)),
                              scale=2.0, strength=2),
        "Artillery Orb A": artillery(anim, "Artillery Explosion A", 22 - 9),
        "Artillery Orb B": artillery(anim, "Artillery Explosion B", 32 - 9),
        "Artillery Explosion A": explosion(anim, wiki_hits(W("421X", 1), hitstop=10, blockstun=20, launch=(1.5, 7.0))),
        "Artillery Explosion B": explosion(anim, wiki_hits(W("421X", 2), hitstop=10, blockstun=20, launch=(1.5, 7.0))),
        "Big Artillery Orb": dict(frames=anim(frames(56, (0, 16)), [1] * 6 + [3] * 11), loop=True, loopFrom=6,
                                  heldDormant=True, minDetonateAge=32, lifetime=300, detonateOnExpire=True,
                                  detonateInto="Big Artillery Explosion", maxPerOwner=1, scale=2.0),
        "Big Artillery Explosion": dict(frames=anim(frames(56, (17, 29)), 2), active=(0, 7),
                                        hits=wiki_hits(W("421X", 4), hitstop=10, blockstun=20, launch=(1.5, 8.0)),
                                        scale=2.0, strength=2),
        # Little pushback: the beams hold the opponent in place rather than pushing them out of their reach.
        "Arc Beam 1": arc_beam(anim, wiki_hits(arc, count=7, hitstop=3, blockstun=48, hitstun=52, pushback=0.3)),
        "Arc Beam 2": arc_beam(anim, wiki_hits(arc, count=7, first=7, hitstop=3, blockstun=14, hitstun=18, pushback=0.3,
                                              last={"blockstun": 58 - 27, "launch": {"x": 2.5, "y": 8.0},
                                                    "knockdown": True})),
    }


def orb(anim, explosion):
    # 214: grows, then floats for 322 ticks; explodes 8 ticks after the opponent comes close. Holding the button
    # pushes it forward.
    return dict(frames=anim(frames(54, (50, 70)), [1] * 12 + [3] * 9), loop=True, loopFrom=12, lifetime=322,
                detectRadius=0.9, detonateDelay=8, detectAfterTicks=12, detonateInto=explosion, maxPerOwner=1,
                pushWhileHeld=True, pushVelocity=(3.0, 0.0), maxHoldTicks=45, scale=2.0)


def artillery(anim, explosion, min_age):
    # 421: harmless while any attack button is held; explodes on release (or at its normal time when tapped).
    return dict(frames=anim(fx(621, (87, 99)), [1] * 6 + [2] * 7), loop=True, loopFrom=6, heldDormant=True,
                minDetonateAge=min_age, lifetime=300, detonateOnExpire=True, detonateInto=explosion,
                maxPerOwner=1, scale=ART_SCALE)


def explosion(anim, hits):
    # The first frames are a small flash; the blast is frames 5-12 (16 active ticks, as on the wiki).
    return dict(frames=anim(fx(631, (0, 15)), [1] + [2] * 15), active=(5, 12), hits=hits, scale=1.8,
                strength=2)


def arc_beam(anim, hits):
    # 3 ticks of growth, 28 active ticks (7 hits, one every 4), then a fade. Follows Aoko; gone if she's hit.
    sprites = fx(621, (29, 50))
    return dict(frames=anim(sprites, [1, 1, 1] + [2] * 14 + [2] * 5), active=(3, 16), hits=hits, maxHits=7,
                hitInterval=4, followOwner=True, vanishWhenOwnerHit=True, scale=ARC_SCALE, strength=9,
                sortingOffset=1)


def build_projectile(name, spec):
    lo, hi = spec.get("active", (0, len(spec["frames"]) - 1) if spec.get("hits") else (1, 0))
    out_frames = []
    for i, (sprite, ticks) in enumerate(spec["frames"]):
        active = lo <= i <= hi and bool(spec.get("hits"))
        out_frames.append({
            "sprite": sprite, "ticks": ticks, "hurtboxes": [],
            "hitboxes": effect_hitbox(sprite, spec.get("shrink", 0.15), spec.get("front", 1.0)) if active else [],
            "hitIndex": 0 if active else -1,
            "setVelocityX": False, "velocityX": 0.0, "setVelocityY": False, "velocityY": 0.0, "spawn": -1,
            "strikeInvuln": False, "throwInvuln": False,
        })
    vec = lambda key: {"x": spec.get(key, (0.0, 0.0))[0], "y": spec.get(key, (0.0, 0.0))[1]}
    hits = spec.get("hits", [])
    return {
        "name": name, "displayName": name, "loop": spec.get("loop", False), "loopFrom": spec.get("loopFrom", 0),
        "frames": out_frames,
        "hits": hits, "maxHits": spec.get("maxHits", max(1, len(hits))), "hitInterval": spec.get("hitInterval", 6),
        "destroyWhenSpent": spec.get("destroyWhenSpent", True), "strength": spec.get("strength", 1),
        "velocity": vec("velocity"), "lifetimeTicks": spec.get("lifetime", 0),
        "followOwner": spec.get("followOwner", False), "vanishWhenOwnerHit": spec.get("vanishWhenOwnerHit", False),
        "maxPerOwner": spec.get("maxPerOwner", 0),
        "detonateInto": spec.get("detonateInto", ""), "detectRadius": spec.get("detectRadius", 0.0),
        "detonateDelay": spec.get("detonateDelay", 8), "detectAfterTicks": spec.get("detectAfterTicks", 0),
        "detonateOnExpire": spec.get("detonateOnExpire", False),
        "heldDormant": spec.get("heldDormant", False), "maxHoldTicks": spec.get("maxHoldTicks", 0),
        "minDetonateAge": spec.get("minDetonateAge", 0),
        "pushWhileHeld": spec.get("pushWhileHeld", False), "pushVelocity": vec("pushVelocity"),
        "child": spec.get("child", ""), "childDelay": spec.get("childDelay", 0),
        "childInterval": spec.get("childInterval", 10), "childCount": spec.get("childCount", 0),
        "childOffset": vec("childOffset"),
        "canvasFromSprite": True, "scale": spec.get("scale", 2.0), "sortingOffset": spec.get("sortingOffset", 1),
    }


def build_special(name, spec, W):
    v = spec["wiki"] if isinstance(spec["wiki"], dict) else W(*spec["wiki"])
    kind = spec.get("kind", SPECIAL)
    button, stance = spec["button"], spec["stance"]
    pre, flash_at = startup_ticks(v["firstActive"])
    segs = active_segments(v["active"])
    spawns = spec.get("spawns", [])
    melee = not spawns
    if not melee:
        segs = []   # the projectile does the hitting

    rec_text = v["recovery"] or ""
    landing_m = re.search(r"Until Landing\s*\+\s*(\d+)", rec_text)
    until_landing = landing_m is not None
    recovery = len(spec["recovery"]) * AIR_RECOVERY_TICKS_PER_FRAME if until_landing else first_int(rec_text, 20)

    # Per-tick timeline.
    active_ticks = sum(t for t, _ in segs) if melee else spec.get("activeTicks", 4)
    if name == "41236C":
        active_ticks = sum(t for t, _ in active_segments(v["active"]))
    if not melee and name != "41236C":
        recovery = max(1, recovery - active_ticks)   # the throwing pose is part of the wiki's recovery
    timeline = []
    for sprite, t in spread(spec["startup"], pre):
        timeline += [dict(sprite=sprite, hit=-1, phase="startup")] * t
    active_hits = []
    for t, h in segs:
        active_hits += [h] * t
    active_hits += [-1] * (active_ticks - len(active_hits))
    k = 0
    for sprite, t in spread(spec["active"], active_ticks):
        for _ in range(t):
            timeline.append(dict(sprite=sprite, hit=active_hits[k], phase="active"))
            k += 1
    for sprite, t in spread(spec["recovery"], recovery):
        timeline += [dict(sprite=sprite, hit=-1, phase="recovery")] * t

    inv = invuln_range(v.get("invuln"))
    events = {}
    for i, s in enumerate(spawns):
        events.setdefault(pre + s["at"], {})["spawn"] = i
    for off, vy in spec.get("vy", []):
        events.setdefault(pre + off, {})["vy"] = vy
    velocity = spec.get("velocity", {})

    def tick_key(i):
        e = timeline[i]
        strike = throw = False
        if inv and inv[0] <= i < inv[1]:
            strike, throw = inv[2], inv[3]
        return (e["sprite"], e["hit"], velocity.get(e["phase"]), strike, throw)

    out_frames = []
    for i in range(len(timeline)):
        key = tick_key(i)
        if out_frames and i not in events and key == out_frames[-1]["_key"]:
            out_frames[-1]["ticks"] += 1
            continue
        sprite, hit_index, vx, strike, throw = key
        f = frame(sprite, 1, stance, hit_index, vx)
        override = spec.get("hitbox")
        if isinstance(override, dict):
            override = override.get(hit_index)
        if hit_index >= 0 and override:
            f["hitboxes"] = override
        f.update(strikeInvuln=strike, throwInvuln=throw, setVelocityY=False, velocityY=0.0, spawn=-1, _key=key)
        ev = events.get(i, {})
        if "vy" in ev:
            f.update(setVelocityY=True, velocityY=ev["vy"])
        if "spawn" in ev:
            f["spawn"] = ev["spawn"]
        out_frames.append(f)
    for f in out_frames:
        del f["_key"]

    # Hits: one per active segment.
    hits = []
    if melee:
        n_hits = max(h for _, h in segs) + 1
        adv = first_int(v["frameAdv"])
        after_first = active_ticks + recovery
        blockstun = max(1, after_first + adv) if adv is not None else 18
        hits = wiki_hits(v, count=n_hits, hitstop=HITSTOP[button], blockstun=blockstun, pushback=PUSHBACK[button],
                         launch=spec.get("launch", (0.0, 0.0)), knockdown=spec.get("knockdown", False))
        for i, l in enumerate(spec.get("hitLaunch", [])):
            hits[i]["launch"] = {"x": l[0], "y": l[1]}
        if spec.get("knockdownLast"):
            hits[-1]["knockdown"] = True
        # Earlier hits of a multi-hit move only need to hold the opponent until the next one.
        for h in hits[:-1]:
            h["hitstun"] = max(h["hitstun"], 20)

    c = cancels(v["cancel"])
    move = {
        "name": name,
        "displayName": name,
        "button": button,
        "stance": stance,
        "commandDir": 0,
        "isThrow": False,
        "kind": kind,
        "motion": spec["motion"],
        "meterCost": COST[kind],
        "fallback": spec.get("fallback", ""),
        "superflashAtTick": flash_at,
        "superflashTicks": FLASH.get(kind, 8) if flash_at >= 0 else 0,
        "spawns": [{k2: s[k2] for k2 in ("projectile", "offset", "count", "interval", "step")} for s in spawns],
        "continueOnLanding": spec.get("continueOnLanding", False),
        "branchIfNoHit": "",
        "branchAtTick": -1,
        "hits": hits,
        "chainLevel": 4,
        **c,
        "recoveryUntilLanding": until_landing,
        "landingRecovery": int(landing_m.group(1)) if until_landing else -1,
        "chargedVersion": spec.get("charged", ""),
        "chargeHoldTicks": spec.get("chargeHold", 0),
        "wikiFirstActive": v["firstActive"], "wikiActive": v["active"], "wikiRecovery": v["recovery"],
        "wikiAdvantage": v["frameAdv"], "wikiCancel": v["cancel"], "wikiGuard": v["guard"],
        "notes": f"damage {v['damage']}; proration {v['proration']}; circuit {v['circuit']}; invuln {v['invuln']}",
        "loop": False,
        "loopFrom": 0,
        "frames": out_frames,
    }
    out = [move]
    if "whiffBranch" in spec:
        # Whiff version: the same move without that spawn; the switch happens the tick before it would appear.
        idx = spec["whiffBranch"]
        spawn_tick = pre + spawns[idx]["at"]
        whiff = json.loads(json.dumps(move))
        whiff["name"] = whiff["displayName"] = name + " (whiff)"
        for f in whiff["frames"]:
            if f["spawn"] == idx:
                f["spawn"] = -1
        whiff["superflashAtTick"] = -1        # already flashed before the switch
        move["branchIfNoHit"] = whiff["name"]
        move["branchAtTick"] = spawn_tick - 1
        out.append(whiff)
    return out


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
        "meter": METER,
        "projectiles": [],
    }

    def W(anchor, version):
        return next(m for m in wiki["moves"] if m["anchor"] == anchor)["versions"][version]

    projectiles = projectile_specs(W)
    spec["projectiles"] = [build_projectile(n, p) for n, p in projectiles.items()]
    for n, s in SPECIALS.items():
        spec["moves"] += build_special(n, s, W)
    names = {m["name"] for m in spec["moves"]}
    for m in spec["moves"]:
        for ref in [m.get("fallback"), m.get("branchIfNoHit"), m.get("chargedVersion")]:
            assert not ref or ref in names, (m["name"], ref)
        for sp in m.get("spawns", []):
            assert sp["projectile"] in projectiles, (m["name"], sp["projectile"])
    for p in spec["projectiles"]:
        for ref in (p["detonateInto"], p["child"]):
            assert not ref or ref in projectiles, (p["name"], ref)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(spec, fh, indent=1)

    for m in spec["moves"]:
        ticks = [f["ticks"] for f in m["frames"]]
        fa = next((i for i, f in enumerate(m["frames"]) if f["hitIndex"] >= 0), None)
        start = sum(ticks[:fa]) if fa is not None else -1
        if m.get("kind"):
            flash = m["superflashAtTick"]
            spawn_ticks = [sum(ticks[:i]) for i, f in enumerate(m["frames"]) if f.get("spawn", -1) >= 0]
            inv = [sum(ticks[:i]) for i, f in enumerate(m["frames"]) if f["strikeInvuln"]]
            print(f"{m['name']:16s} total={sum(ticks):3d} firstActiveTick={start:3d} spawnTicks={spawn_ticks} "
                  f"(wiki {m['wikiFirstActive']}) flash@{flash} hits={[h['damage'] for h in m['hits']]} "
                  f"invuln={(min(inv), max(inv)) if inv else '-'} cost={m['meterCost']} fallback={m['fallback']}")
            continue
        h = m["hits"][0]
        print(f"{m['name']:9s} total={sum(ticks):3d} firstActiveTick={start:3d} (wiki {m['wikiFirstActive']}) "
              f"dmg={h['damage']} guard={h['guard']} bs={h['blockstun']} hs={h['hitstun']} "
              f"cancel N={m['normalCancel']} SE={m['selfChain']} wh={m['whiffCancel']} J={m['jumpCancelOnHit']} "
              f"hitbox={m['frames'][fa]['hitboxes'] if fa is not None else None}")
    print("wrote", OUT)


if __name__ == "__main__":
    sys.exit(main())
