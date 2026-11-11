"""Planche-contact de symboles : python tools/symsheet.py <fichier.json> <sortie.png> [premier] [nombre]
Dessine chaque symbole (traits noirs, broches en rouge, texte) avec son nom — pour contrôle visuel."""
import json, sys, math
from PIL import Image, ImageDraw, ImageFont

def main(src, out, first=0, count=48):
    syms = json.load(open(src, encoding="utf-8"))["symbols"][first:first + count]
    cols, cw, ch, sc = 6, 230, 200, 3.2
    rows = max(1, math.ceil(len(syms) / cols))
    im = Image.new("RGB", (cols * cw, rows * ch), "white")
    d = ImageDraw.Draw(im)
    try: font = ImageFont.truetype("arial.ttf", 11)
    except OSError: font = ImageFont.load_default()
    for i, s in enumerate(syms):
        ox, oy = (i % cols) * cw, (i // cols) * ch
        d.rectangle([ox, oy, ox + cw - 1, oy + ch - 1], outline=(220, 220, 220))
        cx, cy = ox + cw / 2, oy + ch / 2 + 6
        P = lambda p: (cx + p[0] * sc, cy + p[1] * sc)
        for p in s.get("primitives", []):
            k, pts = p["kind"], p.get("pts", [])
            w = max(1, int(round((p.get("w") or 0.35) * sc)))
            if k in ("line", "polyline") and len(pts) >= 2:
                d.line([P(q) for q in pts], fill="black", width=w)
            elif k == "rect":
                (x1, y1), (x2, y2) = P(pts[0]), P(pts[1])
                d.rectangle([min(x1, x2), min(y1, y2), max(x1, x2), max(y1, y2)], outline="black", fill="black" if p.get("filled") else None, width=w)
            elif k in ("circle", "arc"):
                (x, y), r = P(pts[0]), p["r"] * sc
                if k == "circle":
                    d.ellipse([x - r, y - r, x + r, y + r], outline="black", fill="black" if p.get("filled") else None, width=w)
                else:
                    a0, sw = p.get("start", 0), p.get("sweep", 0)
                    d.arc([x - r, y - r, x + r, y + r], min(a0, a0 + sw), max(a0, a0 + sw), fill="black", width=w)
            elif k == "text":
                x, y = P(pts[0]); f = ImageFont.truetype("arial.ttf", max(6, int(p.get("h", 2.5) * sc * 1.1))) if True else font
                d.text((x, y - p.get("h", 2.5) * sc), p["text"], fill="black", font=f)
        for c in s.get("connectionPoints", []):
            x, y = P(c["position"]); d.ellipse([x - 3, y - 3, x + 3, y + 3], fill=(230, 30, 30))
            if c.get("label"): d.text((x + 4, y - 12), c["label"], fill=(200, 30, 30), font=font)
        d.text((ox + 5, oy + 4), s["key"], fill=(0, 70, 160), font=font)
        d.text((ox + 5, oy + ch - 16), s.get("name", "")[:38], fill=(90, 90, 90), font=font)
    im.save(out)
    print(f"{len(syms)} symboles -> {out}")

if __name__ == "__main__":
    a = sys.argv
    main(a[1], a[2], int(a[3]) if len(a) > 3 else 0, int(a[4]) if len(a) > 4 else 48)
