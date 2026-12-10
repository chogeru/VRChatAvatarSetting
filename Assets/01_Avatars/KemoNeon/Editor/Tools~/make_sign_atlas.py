"""Builds StatusSign/KN_SignAtlas.png for KemoNeonStatusSign (run from anywhere: python make_sign_atlas.py).

Layout: 1024 x (256 * 16). Row i (from the top) = status i+1, the last row = digits 0-9 and ':' (11 cells of 93 px,
kept in sign_digits_row.png). R = crisp text, G = glow (Gaussian blur sigma 10, x2). Font: BIZ UDGothic Bold 196 px,
shrunk to fit 930 px for long labels. Keep LABELS in step with KemoNeonStatusSign.Labels.
"""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "..", "StatusSign", "KN_SignAtlas.png")
FONT = "C:/Windows/Fonts/BIZ-UDGothicB.ttc"
LABELS = ["離席中", "作業中", "寝落ち中", "食事中", "お風呂中", "配信中", "話しかけてOK",
          "ミュート中", "聞き専", "撮影中", "ゲーム中", "勉強中", "休憩中", "迷子中", "フレンド募集中"]
ROWS, W, H = 16, 1024, 256


def text_row(text):
    size = 196
    while True:
        f = ImageFont.truetype(FONT, size)
        im = Image.new("L", (W, H))
        d = ImageDraw.Draw(im)
        bb = d.textbbox((0, 0), text, font=f)
        w, h = bb[2] - bb[0], bb[3] - bb[1]
        if w <= 930:
            d.text(((W - w) / 2 - bb[0], (H - h) / 2 - bb[1]), text, font=f, fill=255)
            return im
        size -= 2


def main():
    assert len(LABELS) == ROWS - 1
    r = Image.new("L", (W, H * ROWS))
    g = Image.new("L", (W, H * ROWS))
    for i, t in enumerate(LABELS):
        row = text_row(t)
        r.paste(row, (0, i * H))
        g.paste(row.filter(ImageFilter.GaussianBlur(10)).point(lambda v: min(255, v * 2)), (0, i * H))
    digits = Image.open(os.path.join(HERE, "sign_digits_row.png")).convert("RGBA")
    dr, dg, _, _ = digits.split()
    r.paste(dr, (0, (ROWS - 1) * H))
    g.paste(dg, (0, (ROWS - 1) * H))
    zero = Image.new("L", r.size)
    Image.merge("RGBA", (r, g, zero, Image.new("L", r.size, 255))).save(OUT)
    print("wrote", os.path.normpath(OUT), r.size)


if __name__ == "__main__":
    main()
