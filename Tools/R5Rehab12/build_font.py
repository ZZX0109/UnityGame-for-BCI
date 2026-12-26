"""Build a standalone OFL fallback font from the R5 strings using fontTools."""
from argparse import ArgumentParser
from pathlib import Path
import string

from fontTools import subset
from fontTools.ttLib import TTFont

parser = ArgumentParser(description=__doc__)
parser.add_argument("--source", type=Path, default="/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc")
parser.add_argument("--scripts", type=Path, default="Assets/VirtualHand/Experiments/R5Rehab12")
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
files = sorted(args.scripts.rglob("*.cs"))
if not files:
    parser.error("No R5 scripts found")
chars = set(string.printable) | {c for f in files for c in f.read_text(encoding="utf-8-sig") if ord(c) > 127}
chars = {c for c in chars if c.isprintable() or c == "\u3000"}
font = TTFont(args.source, fontNumber=2, recalcTimestamp=False)
if font["name"].getDebugName(1) != "Noto Sans CJK SC":
    parser.error("Expected Noto Sans CJK SC face 2")
options = subset.Options()
options.name_IDs = ["*"]
options.name_languages = ["*"]
options.layout_features = ["*"]
subsetter = subset.Subsetter(options=options)
subsetter.populate(text="".join(sorted(chars)))
subsetter.subset(font)
# Keep copyright and OFL names while giving this derivative its own family.
family = "Rehab UI SC"
postscript = "RehabUiSC-Regular"
names = {1: family, 3: "RehabUiSC:1.0", 4: family, 6: postscript, 16: family}
for rec in font["name"].names:
    if rec.nameID in names:
        rec.string = names[rec.nameID].encode(rec.getEncoding())
cff = font["CFF "].cff
cff.fontNames = [postscript]
top = cff.topDictIndex[0]
top.FullName = top.FamilyName = family
for i, fd in enumerate(top.FDArray):
    fd.FontName = postscript + "-" + str(i)
args.output.parent.mkdir(exist_ok=True, parents=True)
font.save(args.output)
result = TTFont(args.output)
missing = chars.difference(map(chr, result.getBestCmap()))
if missing:
    raise SystemExit("Missing glyphs: " + "".join(sorted(missing)))
print(f"{args.output}: {len(chars)} distinct code points, all mapped")
