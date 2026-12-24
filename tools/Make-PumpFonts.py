#!/usr/bin/env python3
"""Makes the fonts of the ready-made cooler displays: python3 tools/Make-PumpFonts.py (needs fonttools and uharfbuzz).

Reads Inter, Fira Sans and DejaVu Sans Mono from /usr/share/fonts, keeps the Latin letters, digits and signs, and writes
src/SpaceDeck.App/Assets/Fonts/*.otf|ttf and their widths for SpaceDeck.Core (Screens/Art/ArtFontWidths.txt).
Each file is its own family "SD ...", regular style. The digits of equal width are also at U+E000-U+E009.
"""
import pathlib
import uharfbuzz as hb
from fontTools import subset
from fontTools.pens.boundsPen import BoundsPen
from fontTools.ttLib import TTFont

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "src/SpaceDeck.App/Assets/Fonts"
INTER = "/usr/share/fonts/opentype/inter/Inter-%s.otf"
FIRA = "/usr/share/fonts/truetype/google-fonts/ofl/firasans/FiraSans-%s.ttf"
MONO = "/usr/share/fonts/truetype/dejavu/%s.ttf"
FONTS = {f"Inter{n}": INTER % n for n in
         ("ExtraLight", "Light", "Regular", "Medium", "SemiBold", "Bold", "ExtraBold", "Black",
          "MediumItalic", "SemiBoldItalic", "BoldItalic", "ExtraBoldItalic", "BlackItalic")}
FONTS["InterItalic"] = INTER % "Italic"
FONTS |= {"FiraSemiBoldItalic": FIRA % "SemiBoldItalic", "FiraExtraBoldItalic": FIRA % "ExtraBoldItalic",
          "Mono": MONO % "DejaVuSansMono", "MonoBold": MONO % "DejaVuSansMono-Bold"}
SIGNS = "°%·–—…←→↑↓↗↘×−‘’“”•′″✓▲▼◀▶●■◆"
CHARS = sorted(set(range(0x20, 0x7F)) | set(range(0xA1, 0x180)) | set(map(ord, SIGNS)))
KERNED = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz°%.,:/-"


def cap_height(font):
    pen = BoundsPen(font.getGlyphSet())
    font.getGlyphSet()["H"].draw(pen)
    return pen.bounds[3]


lines = []
for name, path in FONTS.items():
    font = TTFont(path)
    cmap = font.getBestCmap()
    tnum = {}
    if "GSUB" in font:
        for f in font["GSUB"].table.FeatureList.FeatureRecord:
            if f.FeatureTag == "tnum":
                for i in f.Feature.LookupListIndex:
                    for st in font["GSUB"].table.LookupList.Lookup[i].SubTable:
                        st = getattr(st, "ExtSubTable", st)
                        tnum |= getattr(st, "mapping", {})
    for table in font["cmap"].tables:
        if table.isUnicode():
            for d in range(10):
                table.cmap[0xE000 + d] = tnum.get(cmap[0x30 + d], cmap[0x30 + d])
    options = subset.Options(layout_features=["kern"], name_IDs=[0, 1, 2, 4, 5, 6, 13, 14], notdef_outline=True, hinting=False)
    s = subset.Subsetter(options)
    s.populate(unicodes=CHARS + list(range(0xE000, 0xE00A)))
    s.subset(font)
    family = "SD " + name
    for n in font["name"].names:
        text = {1: family, 2: "Regular", 4: family, 6: family.replace(" ", "-")}.get(n.nameID)
        if text:
            n.string = text
    font["OS/2"].usWeightClass = 400
    font["OS/2"].fsSelection = (font["OS/2"].fsSelection & ~0x21) | 0x40
    font["head"].macStyle = 0
    if "CFF " in font:
        cff = font["CFF "].cff
        cff.fontNames = [family.replace(" ", "-")]
        cff.topDictIndex[0].FamilyName, cff.topDictIndex[0].FullName, cff.topDictIndex[0].Weight = family, family, "Regular"
    out = OUT / f"SD-{name}{pathlib.Path(path).suffix}"
    font.save(out)

    em, cmap, hmtx = font["head"].unitsPerEm, font.getBestCmap(), font["hmtx"]
    unit = lambda v: round(v * 1000 / em)
    lines.append(f"{name}|{out.name}|{unit(font['hhea'].ascent)}|{unit(-font['hhea'].descent)}|"
                 f"{unit(cap_height(font))}")
    lines.append(" ".join(f"{c:x}:{unit(hmtx[g][0])}" for c, g in sorted(cmap.items())))
    face = hb.Font(hb.Face(out.read_bytes()))
    pairs = []
    for a in KERNED:
        for b in KERNED:
            buf = hb.Buffer(); buf.add_str(a + b); buf.guess_segment_properties()
            hb.shape(face, buf, {"kern": True})
            k = unit(buf.glyph_positions[0].x_advance - hmtx[cmap[ord(a)]][0])
            if abs(k) >= 8:
                pairs.append(f"{a}{b}{k}")
    lines.append(" ".join(pairs))
(ROOT / "src/SpaceDeck.Core/Screens/Art/ArtFontWidths.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
