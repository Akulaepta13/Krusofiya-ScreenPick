"""Render the OCR benchmark. Drag endpoints come from the font, independently of OCR."""
import csv
import sys
from itertools import product
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

source, output = map(Path, sys.argv[1:])
with source.open(encoding="utf-8-sig") as data:
    lines = [row["Expected"] for row in csv.DictReader(data)]
assert len(lines) == 26 and all(line and "\t" not in line and "\n" not in line for line in lines)
output.mkdir()
with (output / "rows.tsv").open("x", encoding="utf-8") as rows:
    for n, (face, px, dark) in enumerate(product(("segoeui", "consola", "arial"), (16, 22, 28), (False, True))):
        font = ImageFont.truetype(f"C:/Windows/Fonts/{face}.ttf", px)
        image = Image.new("RGB", (1100, 1330), "#1f2229" if dark else "white")
        draw = ImageDraw.Draw(image)
        for i, line in enumerate(lines):
            pos = (24, 15 + i * 50)
            draw.text(pos, line, font=font, fill="#f0f1f5" if dark else "#141c27")
            left, top, right, bottom = draw.textbbox(pos, line, font=font)
            assert right <= image.width and bottom <= image.height
            print(n, i, left + 2, (top + bottom) // 2, right - 2, line, sep="\t", file=rows)
        image.save(output / f"{n}.png")
