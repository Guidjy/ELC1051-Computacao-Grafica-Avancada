"""Extracts move data from a locally saved Mizuumi wiki character page (MBAACC layout).

Usage: python -I Tools/wiki_moves.py <saved_page.html> <output.json>

The saved page is treated as data only: it is parsed with regular expressions, never executed.
Each move is an <h5 id="..."> heading followed by a "wikitable" whose header cell holds the move
name and image(s), and whose inner table holds two data rows:
  Damage | Red Damage | Proration | Cancel | Guard
  First Active | Active | Recovery | Frame Adv | Circuit | Invuln
Moves with several versions (e.g. 5C and 5[C]) repeat those rows inside the same table.
"""
import html
import json
import re
import sys


def text(fragment):
    fragment = re.sub(r"<br\s*/?>", "\n", fragment)
    fragment = re.sub(r"<[^>]+>", "", fragment)
    return re.sub(r"[ \t]+", " ", html.unescape(fragment)).strip()


def cells(row_html):
    return [text(c) for c in re.findall(r"<t[dh][^>]*>(.*?)</t[dh]>", row_html, re.S)]


def parse(src):
    moves = []
    sections = []  # current h3/h4 headings
    pattern = re.compile(r'<h([3-5]) id="([^"]+)"[^>]*>(.*?)</h\1>', re.S)
    heads = list(pattern.finditer(src))
    for i, m in enumerate(heads):
        level, anchor, title = int(m.group(1)), m.group(2), text(m.group(3))
        if level < 5:
            sections = sections[: level - 3] + [title]
            continue
        end = heads[i + 1].start() if i + 1 < len(heads) else len(src)
        body = src[m.end():end]
        t0 = body.find('<table class="wikitable"')
        if t0 < 0:
            continue
        body = body[t0:]

        header = re.search(r"<th[^>]*>(.*?)</th>\s*<td", body, re.S)
        header_html = header.group(1) if header else ""
        names = [text(n) for n in re.findall(r"<big>(.*?)</big>", header_html, re.S)]
        images = [s.rsplit("/", 1)[-1] for s in re.findall(r'<img[^>]+src="([^"]+)"', header_html)]
        files = re.findall(r'href="https://mizuumi\.wiki/w/File:([^"]+)"', header_html)

        block_end = body.find('<div class="mw-heading')
        if block_end > 0:
            body = body[:block_end]
        rows = re.findall(r"<tr[^>]*>(.*?)</tr>", body, re.S)
        data_rows = []
        descriptions = []
        for r in rows:
            if "<th" in r or "frameChart" in r:
                continue
            if "text-align:left" in r:
                descriptions.append(text(r))
                continue
            c = cells(r)
            if c and any(c):
                data_rows.append(c)

        versions = []
        j = 0
        while j + 1 < len(data_rows):
            a, b = data_rows[j], data_rows[j + 1]
            if len(a) == 5 and len(b) == 6:
                versions.append({
                    "damage": a[0], "redDamage": a[1], "proration": a[2], "cancel": a[3], "guard": a[4],
                    "firstActive": b[0], "active": b[1], "recovery": b[2], "frameAdv": b[3],
                    "circuit": b[4], "invuln": b[5],
                })
                j += 2
            else:
                j += 1

        desc = "\n---\n".join(d for d in descriptions if d)

        moves.append({
            "anchor": anchor,
            "section": " / ".join(sections),
            "names": names,
            "images": images,
            "imageFiles": files,
            "versions": versions,
            "description": desc[:1500],
        })
    return moves


def main():
    src = open(sys.argv[1], encoding="utf-8", errors="replace").read()
    moves = parse(src)
    stats = {}
    for key in ("Health", "Walk", "Dash", "Jump", "Air", "Back"):
        for m in re.finditer(r"<t[hd][^>]*>([^<]*%s[^<]*)</t[hd]>\s*<td[^>]*>(.*?)</td>" % key, src):
            stats[text(m.group(1))] = text(m.group(2))
    with open(sys.argv[2], "w", encoding="utf-8") as f:
        json.dump({"stats": stats, "moves": moves}, f, indent=2, ensure_ascii=False)
    print(f"{len(moves)} moves, {sum(len(m['versions']) for m in moves)} versions, {len(stats)} stats")


if __name__ == "__main__":
    main()
