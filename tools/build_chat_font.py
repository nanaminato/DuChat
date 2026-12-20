"""Regenerate DuChatSans.ttf with fonttools 4.69.1, only when updating fonts.

Inputs: NotoSansSC.ttf from DuChat 0f8e4ef and Google Fonts' ofl/notoemoji/NotoEmoji[wght].ttf.
Keep both SIL OFL notices with the generated font. No runtime font downloads.
"""
import sys
from fontTools.ttLib import TTFont
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.recordingPen import DecomposingRecordingPen


def build(base, symbols, output):
    font = TTFont(base, recalcTimestamp=False)
    emoji = TTFont(symbols)
    glyphs = emoji.getGlyphSet(location={"wght": 400})
    mapping = font.getBestCmap().copy()
    scale = font["head"].unitsPerEm / emoji["head"].unitsPerEm
    for tag in ("gvar", "hmtx", "vmtx", "glyf", "GSUB", "GPOS", "GDEF"):
        font[tag]  # Decode with the original glyph count.
    advances = font["HVAR"].table
    assert advances.AdvWidthMap is None
    widths = advances.VarStore.VarData[0]
    assert widths.ItemCount == len(font.getGlyphOrder())
    for code, name in sorted(emoji.getBestCmap().items()):
        if code in mapping or not (0x1F000 <= code <= 0x1FAFF or 0x2600 <= code <= 0x27BF):
            continue
        pen = DecomposingRecordingPen(glyphs)
        glyphs[name].draw(pen)
        if not pen.value:
            continue
        target = TTGlyphPen(None)
        pen.replay(TransformPen(target, (scale, 0, 0, scale, 0, 0)))
        glyph = target.glyph()
        key = f"symbol{code:X}"
        glyph.recalcBounds(font["glyf"])
        font["glyf"][key] = glyph
        font["hmtx"][key] = (round(glyphs[name].width * scale), glyph.xMin)
        font["vmtx"][key] = (1000, 880 - glyph.yMax)
        font["gvar"].variations[key] = []
        widths.Item.append([0] * widths.VarRegionCount)
        widths.ItemCount += 1
        for table in font["cmap"].tables:
            if table.format == 12 or (table.format == 4 and code <= 0xFFFF):
                table.cmap[code] = key
    for record in font["name"].names:
        if record.nameID in (1, 3, 4, 6, 16, 25):
            value = record.toUnicode().replace("Noto Sans SC", "DuChat Sans").replace("NotoSansSC", "DuChatSans")
            record.string = value.encode(record.getEncoding())
    font["name"].setName("DuChat Sans", 1, 3, 1, 1033)
    font["name"].setName("DuChat Sans", 16, 3, 1, 1033)
    font["name"].setName("DuChat Sans Regular", 4, 3, 1, 1033)
    font["name"].setName("DuChatSans-Regular", 6, 3, 1, 1033)
    font.save(output)
    result = TTFont(output).getBestCmap()
    assert mapping.keys() <= result.keys()
    assert all(ord(c) in result for c in "中文こんにちはEspaña😀😄😂😊😍🥰👍👏🙏💪👌👋❤🎉🔥☕🌟🎁")
    print(f"Preserved {len(mapping)} mappings, added {len(result) - len(mapping)} symbols")


if __name__ == "__main__":
    build(*sys.argv[1:])
