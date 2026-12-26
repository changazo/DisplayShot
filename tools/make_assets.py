"""Generates DisplayShot's artwork: the logo, the app icon and the toolbar glyphs.

Everything is drawn from simple shapes (and Palatino Linotype Bold for the monogram and the
text-tool "T"), supersampled 8x and downsampled, so the PNGs in assets/ can be rebuilt at any time:

    python tools/make_assets.py

Requires Pillow. Palette and fonts follow https://github.com/changazo/page.
"""
import os
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ASSETS = os.path.join(HERE, "..", "assets")               # embedded in the exe
DOC_IMAGES = os.path.join(HERE, "..", "docs", "images")   # README / branding only
FONTS = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts")
SERIF_BOLD = os.path.join(FONTS, "palab.ttf")        # Palatino Linotype Bold (the page's serif on Windows)
SANS_SEMIBOLD = os.path.join(FONTS, "seguisb.ttf")   # Segoe UI Semibold (the page's sans on Windows)

# Palette (changazo/page, dark theme first)
LAVENDER = (0xED, 0xE5, 0xFF)
GRAPE = (0x6B, 0x4E, 0x71)
CHARCOAL = (0x3A, 0x44, 0x54)
SLATE = (0x53, 0x68, 0x7E)
BLUSH = (0xF5, 0xDD, 0xDD)
DARK_BG = (0x2A, 0x31, 0x3F)

SS = 8   # supersampling factor
OUT = 4  # glyph PNGs are written at 4x their design size; the app scales them to the monitor's DPI


def canvas(w, h, bg=(0, 0, 0, 0)):
    im = Image.new("RGBA", (w * SS, h * SS), bg)
    return im, ImageDraw.Draw(im)


def finish(im, w, h):
    return im.resize((w * OUT, h * OUT), Image.LANCZOS)


def s(v):
    """Scale a coordinate (or tuple of coordinates) from glyph units to the supersampled canvas."""
    if isinstance(v, (tuple, list)):
        return [x * SS for x in v]
    return v * SS


def rounded_line(d, pts, width, color):
    d.line([tuple(s(p)) for p in pts], fill=color, width=int(s(width)), joint="curve")
    r = s(width) / 2
    for p in (pts[0], pts[-1]):
        x, y = s(p)
        d.ellipse([x - r, y - r, x + r, y + r], fill=color)


# --------------------------------------------------------------------------------------------
# Monogram (logo and app icon), same geometry as the JCCh favicon: Palatino Linotype Bold at
# 204/512 of the square, second line indented to make a staircase.

def monogram(size, bg, fg, top="Di", bottom="Sh"):
    big = 512 * 4
    im = Image.new("RGBA", (big, big), bg + (255,))
    d = ImageDraw.Draw(im)
    f = ImageFont.truetype(SERIF_BOLD, 204 * 4)
    # favicon: line 1 baseline-left at (88, 238), line 2 at (164, 410); re-centre the block horizontally
    x1, y1, x2, y2 = 88 * 4, 238 * 4, 164 * 4, 410 * 4
    b1 = d.textbbox((x1, y1), top, font=f, anchor="ls")
    b2 = d.textbbox((x2, y2), bottom, font=f, anchor="ls")
    left, right = min(b1[0], b2[0]), max(b1[2], b2[2])
    dx = (big - (right - left)) // 2 - left
    d.text((x1 + dx, y1), top, font=f, fill=fg + (255,), anchor="ls")
    d.text((x2 + dx, y2), bottom, font=f, fill=fg + (255,), anchor="ls")
    return im.resize((size, size), Image.LANCZOS)


def camera_logo(size, body, fg, top="Di", bottom="Sh"):
    """App logo: a soft camera silhouette (rounded body, trapezoid viewfinder blended into it with
    smooth joints) carrying the Di/Sh monogram, laid out like the favicon's staircase.
    Transparent around the camera."""
    from PIL import ImageFilter
    k4 = 4                                   # draw on a 2048 canvas (512 units x 4)
    big = 512 * k4
    mask = Image.new("L", (big, big), 0)
    md = ImageDraw.Draw(mask)
    md.rounded_rectangle([v * k4 for v in (24, 150, 488, 456)], radius=92 * k4, fill=255)          # body
    md.polygon([(x * k4, y * k4) for x, y in [(150, 214), (190, 100), (322, 100), (362, 214)]], fill=255)  # viewfinder
    # blend: blur + threshold rounds the viewfinder's corners and fills the joints with smooth curves
    mask = mask.filter(ImageFilter.GaussianBlur(14 * k4)).point(lambda v: 255 if v >= 128 else 0)
    mask = mask.filter(ImageFilter.GaussianBlur(1.2 * k4))   # anti-aliased edge
    im = Image.new("RGBA", (big, big), body + (0,))
    im.putalpha(mask)
    d = ImageDraw.Draw(im)
    # monogram scaled into the body: favicon geometry x 0.74, block centred in the body
    k = 0.74
    f = ImageFont.truetype(SERIF_BOLD, int(204 * k * k4))
    oy = (150 + (456 - 150 - 320 * k) / 2) - 92 * k
    x1, y1 = 88 * k, 238 * k + oy
    x2, y2 = 164 * k, 410 * k + oy
    b1 = d.textbbox((x1 * k4, y1 * k4), top, font=f, anchor="ls")
    b2 = d.textbbox((x2 * k4, y2 * k4), bottom, font=f, anchor="ls")
    dx = (24 + 488) / 2 * k4 - (min(b1[0], b2[0]) + max(b1[2], b2[2])) / 2
    d.text((x1 * k4 + dx, y1 * k4), top, font=f, fill=fg + (255,), anchor="ls")
    d.text((x2 * k4 + dx, y2 * k4), bottom, font=f, fill=fg + (255,), anchor="ls")
    return im.resize((size, size), Image.LANCZOS)


def wordmark():
    """README banner: monogram square + 'DisplayShot' in the serif, on the dark background."""
    h, pad = 200, 36
    mark = camera_logo(h - 2 * pad + 12, GRAPE, (255, 255, 255))
    f = ImageFont.truetype(SERIF_BOLD, 92 * 2)
    tmp = ImageDraw.Draw(Image.new("RGBA", (1, 1)))
    tw = tmp.textbbox((0, 0), "DisplayShot", font=f)[2] // 2
    w = pad + mark.width + 40 + tw + pad
    im = Image.new("RGBA", (w * 2, h * 2), DARK_BG + (255,))
    im.alpha_composite(mark.resize((mark.width * 2, mark.height * 2), Image.LANCZOS), ((pad - 6) * 2, (pad - 8) * 2))
    d = ImageDraw.Draw(im)
    d.text(((pad + mark.width + 40) * 2, h), "DisplayShot", font=f, fill=LAVENDER + (255,), anchor="lm")
    return im.resize((w, h), Image.LANCZOS)


# --------------------------------------------------------------------------------------------
# Toolbar glyphs: 32x32, Lavender on transparent (button states are drawn by the app).

def glyph_rect():
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((7, 9, 25, 23)), radius=s(2), outline=LAVENDER, width=s(2))
    return finish(im, 32, 32)


def glyph_oval():
    im, d = canvas(32, 32)
    d.ellipse(s((6, 8, 26, 24)), outline=LAVENDER, width=s(2))
    return finish(im, 32, 32)


def glyph_brush():
    im, d = canvas(32, 32)
    rounded_line(d, [(25, 7), (16.5, 15.5)], 2.6, LAVENDER)          # handle
    rounded_line(d, [(16, 16), (13.5, 18.5)], 4.2, LAVENDER)         # ferrule
    d.polygon([tuple(s(p)) for p in [(14.8, 17.2), (12.8, 15.2), (9.5, 18.6), (7.0, 24.6), (13.2, 21.4)]],
              fill=LAVENDER)                                         # bristles, swept to a point
    return finish(im, 32, 32)


def glyph_text():
    im, d = canvas(32, 32)
    f = ImageFont.truetype(SERIF_BOLD, s(25))
    d.text((s(16), s(16.5)), "T", font=f, fill=LAVENDER, anchor="mm")
    return finish(im, 32, 32)


def glyph_undo():
    im, d = canvas(32, 32)
    w = 2.4
    d.polygon([tuple(s(p)) for p in [(5.0, 12.5), (12.0, 7.2), (12.0, 17.8)]], fill=LAVENDER)   # arrowhead
    rounded_line(d, [(11, 12.5), (18.5, 12.5)], w, LAVENDER)                                 # shaft
    d.arc(s((12.5, 12.5 - w / 2 + 0.0, 25.5, 25.5)), start=270, end=90, fill=LAVENDER, width=int(s(w)))   # hook
    rounded_line(d, [(19, 25.5 - w / 2 + 0.05), (12.5, 25.5 - w / 2 + 0.05)], w, LAVENDER)   # tail
    return finish(im, 32, 32)


def glyph_line():
    im, d = canvas(32, 32)
    rounded_line(d, [(8, 24), (24, 8)], 2.4, LAVENDER)
    return finish(im, 32, 32)


def glyph_folder():
    """Save as: a folder (the Explorer dialog)."""
    im, d = canvas(32, 32)
    outline = [(6, 9), (12.5, 9), (14.5, 11.5), (26, 11.5), (26, 24), (6, 24)]
    d.line([tuple(s(p)) for p in outline + [outline[0]]], fill=LAVENDER, width=int(s(2)), joint="curve")
    d.line([tuple(s(p)) for p in [(6, 15), (26, 15)]], fill=LAVENDER, width=int(s(2)))
    return finish(im, 32, 32)


def glyph_gear():
    """Toolbar settings: show or hide buttons."""
    import math
    im, d = canvas(32, 32)
    cx, cy, teeth = 16, 16, 8
    r_out, r_in, r_hole = 10.2, 7.6, 3.2
    pts = []
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4) - math.pi / 2
        r = r_out if i % 4 in (1, 2) else r_in
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    d.polygon([tuple(s(p)) for p in pts], fill=LAVENDER)
    d.ellipse(s((cx - r_hole, cy - r_hole, cx + r_hole, cy + r_hole)), fill=(0, 0, 0, 0))
    return finish(im, 32, 32)


def glyph_arrow():
    im, d = canvas(32, 32)
    rounded_line(d, [(8, 24), (19.6, 12.4)], 2.4, LAVENDER)
    d.polygon([tuple(s(p)) for p in [(25.5, 6.5), (22.6, 16.0), (16.0, 9.4)]], fill=LAVENDER)
    return finish(im, 32, 32)


def glyph_pixelate():
    """Pixelate: a 4x4 mosaic of squares at mixed intensities."""
    im, d = canvas(32, 32)
    pattern = ["#.o#", "o#.o", "#o#.", ".#o#"]
    alpha = {"#": 255, "o": 150, ".": 70}
    cell, gap, x0, y0 = 4.0, 0.9, 7.0, 7.0
    for r, row in enumerate(pattern):
        for c, ch in enumerate(row):
            x, y = x0 + c * (cell + gap), y0 + r * (cell + gap)
            d.rectangle(s((x, y, x + cell, y + cell)), fill=LAVENDER + (alpha[ch],))
    return finish(im, 32, 32)


def glyph_close():
    im, d = canvas(32, 32)
    rounded_line(d, [(10, 10), (22, 22)], 2.6, LAVENDER)
    rounded_line(d, [(22, 10), (10, 22)], 2.6, LAVENDER)
    return finish(im, 32, 32)


def glyph_copy():
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((12, 6, 25, 20)), radius=s(2), outline=LAVENDER, width=s(2))
    # front sheet: clear the back sheet under it, then outline it
    d.rounded_rectangle(s((7, 11.5, 20, 25.5)), radius=s(2), fill=(0, 0, 0, 0))
    d.rounded_rectangle(s((7, 11.5, 20, 25.5)), radius=s(2), outline=LAVENDER, width=s(2))
    return finish(im, 32, 32)


def glyph_save():
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((7, 7, 25, 25)), radius=s(2.5), outline=LAVENDER, width=s(2))
    d.rectangle(s((11.5, 7, 20.5, 12.5)), outline=LAVENDER, width=s(2))   # shutter
    d.rounded_rectangle(s((10.5, 16.5, 21.5, 25)), radius=s(1), fill=LAVENDER)   # label
    return finish(im, 32, 32)


def glyph_pen(diameter):
    im, d = canvas(28, 28)
    r = diameter / 2
    d.ellipse(s((14 - r, 14 - r, 14 + r, 14 + r)), fill=LAVENDER)
    return finish(im, 28, 28)


def _find_font(candidates):
    for p in candidates:
        if p and os.path.isfile(p):
            return p
    return None


def load_sans_bold(px):
    p = _find_font([
        SANS_SEMIBOLD,
        os.path.join(FONTS, "segoeuib.ttf"),
        "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
    ])
    return ImageFont.truetype(p, int(px)) if p else ImageFont.load_default()


# --------------------------------------------------------------------------------------------
# Eccentric-only supersampled glyphs (assets/eccentric/*.png, 32x32 design units -> 128x128).
# Strictly excluded from Basic's 17-resource manifest so DisplayShot.exe remains unchanged.

def glyph_highlight():
    """Chisel-tip highlighter marker over a translucent highlight stroke."""
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((6, 21.5, 25, 25.5)), radius=s(1.6), fill=LAVENDER + (115,))
    # Marker body (angled parallelogram)
    body = [(11.5, 16.0), (20.5, 7.0), (25.0, 11.5), (16.0, 20.5)]
    d.polygon([tuple(s(p)) for p in body], outline=LAVENDER, width=int(s(1.8)))
    d.polygon([tuple(s(p)) for p in [(15.2, 12.3), (20.5, 7.0), (25.0, 11.5), (19.7, 16.8)]], fill=LAVENDER)
    # Chisel tip
    tip = [(11.5, 16.0), (16.0, 20.5), (10.5, 22.0), (8.2, 19.7)]
    d.polygon([tuple(s(p)) for p in tip], fill=LAVENDER)
    return finish(im, 32, 32)


def glyph_step():
    """Auto-numbered step badge: filled Lavender circle with crisp '1' cutout."""
    im, d = canvas(32, 32)
    d.ellipse(s((6, 6, 26, 26)), fill=LAVENDER)
    f = load_sans_bold(s(15.5))
    d.text((s(16), s(16.2)), "1", font=f, fill=(0, 0, 0, 0), anchor="mm")
    return finish(im, 32, 32)


def glyph_spotlight():
    """Spotlight dim frame with crisp illuminated center aperture."""
    im, d = canvas(32, 32)
    # Soft outer frame representing dimmed region
    d.rounded_rectangle(s((5.5, 7, 26.5, 25)), radius=s(2.5), fill=LAVENDER + (68,), outline=LAVENDER, width=int(s(1.8)))
    # Clear illuminated cutout + crisp bright ring
    d.ellipse(s((10.5, 10.5, 21.5, 21.5)), fill=(0, 0, 0, 0))
    d.ellipse(s((10.5, 10.5, 21.5, 21.5)), outline=LAVENDER, width=int(s(2.0)))
    return finish(im, 32, 32)


def glyph_redact():
    """Irreversible opaque solid redaction bar (distinct from pixelate mosaic)."""
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((5.5, 9.5, 26.5, 22.5)), radius=s(2.2), fill=LAVENDER)
    # Crisp cutout keyhole/shield notch in center to signify secure masking
    d.ellipse(s((13.6, 12.6, 18.4, 17.4)), fill=(0, 0, 0, 0))
    d.rectangle(s((14.9, 16.2, 17.1, 19.8)), fill=(0, 0, 0, 0))
    return finish(im, 32, 32)


def glyph_blur():
    """Cosmetic blur: concentric soft-alpha Gaussian rings."""
    im, d = canvas(32, 32)
    d.ellipse(s((6.0, 6.0, 26.0, 26.0)), fill=LAVENDER + (52,))
    d.ellipse(s((9.0, 9.0, 23.0, 23.0)), fill=LAVENDER + (115,))
    d.ellipse(s((12.0, 12.0, 20.0, 20.0)), fill=LAVENDER + (205,))
    d.ellipse(s((14.2, 14.2, 17.8, 17.8)), fill=LAVENDER + (255,))
    return finish(im, 32, 32)


def glyph_eraser():
    """Object eraser: angled block eraser over cleared baseline."""
    im, d = canvas(32, 32)
    rounded_line(d, [(7, 24.5), (25, 24.5)], 2.0, LAVENDER + (140,))
    # Back half filled, front half outlined
    top = [(14.5, 7.5), (24.5, 13.5), (19.5, 20.5), (9.5, 14.5)]
    bot = [(9.5, 14.5), (19.5, 20.5), (16.5, 24.0), (10.5, 24.0), (7.5, 18.5)]
    d.polygon([tuple(s(p)) for p in top], fill=LAVENDER)
    d.polygon([tuple(s(p)) for p in bot], outline=LAVENDER, width=int(s(2.0)))
    return finish(im, 32, 32)


def glyph_eyedropper():
    """Precision eyedropper pipette."""
    im, d = canvas(32, 32)
    # Bulb
    d.ellipse(s((18.5, 6.0, 26.0, 13.5)), fill=LAVENDER)
    # Collar
    rounded_line(d, [(16.5, 9.5), (22.5, 15.5)], 2.4, LAVENDER)
    # Barrel
    tube = [(18.5, 12.0), (20.8, 14.3), (12.0, 23.1), (9.7, 20.8)]
    d.polygon([tuple(s(p)) for p in tube], outline=LAVENDER, width=int(s(1.9)))
    # Tip
    rounded_line(d, [(10.8, 22.0), (7.0, 25.5)], 2.0, LAVENDER)
    return finish(im, 32, 32)


def glyph_pin():
    """Always-on-top diagonal pushpin."""
    im, d = canvas(32, 32)
    # Pin head & neck
    rounded_line(d, [(17.5, 6.8), (25.2, 14.5)], 2.8, LAVENDER)
    d.polygon([tuple(s(p)) for p in [(18.2, 9.5), (22.5, 13.8), (16.8, 19.5), (12.5, 15.2)]], fill=LAVENDER)
    rounded_line(d, [(10.5, 13.8), (18.2, 21.5)], 2.6, LAVENDER)
    # Needle
    rounded_line(d, [(13.8, 18.2), (7.0, 25.0)], 2.2, LAVENDER)
    return finish(im, 32, 32)


def glyph_beautify():
    """Beautify & Compose: framed rounded card with 4-point sparkle."""
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((6.5, 9.5, 22.5, 24.5)), radius=s(3.0), outline=LAVENDER, width=int(s(2.0)))
    # Sparkle at top-right
    cx, cy = 22.5, 9.5
    spark = [
        (cx, cy - 4.6), (cx + 1.3, cy - 1.3),
        (cx + 4.6, cy), (cx + 1.3, cy + 1.3),
        (cx, cy + 4.6), (cx - 1.3, cy + 1.3),
        (cx - 4.6, cy), (cx - 1.3, cy - 1.3),
    ]
    d.polygon([tuple(s(p)) for p in spark], fill=LAVENDER)
    return finish(im, 32, 32)


def glyph_ocr():
    """Offline OCR: 4 corner scan brackets framing clean text lines."""
    im, d = canvas(32, 32)
    w = 2.1
    # Corners
    rounded_line(d, [(6.5, 11.5), (6.5, 6.5), (11.5, 6.5)], w, LAVENDER)
    rounded_line(d, [(20.5, 6.5), (25.5, 6.5), (25.5, 11.5)], w, LAVENDER)
    rounded_line(d, [(6.5, 20.5), (6.5, 25.5), (11.5, 25.5)], w, LAVENDER)
    rounded_line(d, [(20.5, 25.5), (25.5, 25.5), (25.5, 20.5)], w, LAVENDER)
    # Text lines inside
    rounded_line(d, [(10.5, 12.2), (21.5, 12.2)], 2.1, LAVENDER)
    rounded_line(d, [(10.5, 16.2), (21.5, 16.2)], 2.1, LAVENDER)
    rounded_line(d, [(10.5, 20.2), (17.5, 20.2)], 2.1, LAVENDER)
    return finish(im, 32, 32)


def glyph_scroll():
    """Scrolling capture: tall frame with up/down scroll arrows."""
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((8, 6, 24, 26)), radius=s(2.4), outline=LAVENDER, width=int(s(2.0)))
    # Up chevron
    rounded_line(d, [(12.5, 13.0), (16.0, 9.8), (19.5, 13.0)], 2.0, LAVENDER)
    # Down chevron
    rounded_line(d, [(12.5, 19.0), (16.0, 22.2), (19.5, 19.0)], 2.0, LAVENDER)
    return finish(im, 32, 32)


def glyph_record():
    """Motion recording: outer ring + solid center record circle."""
    im, d = canvas(32, 32)
    d.ellipse(s((6.5, 6.5, 25.5, 25.5)), outline=LAVENDER, width=int(s(2.1)))
    d.ellipse(s((11.5, 11.5, 20.5, 20.5)), fill=LAVENDER)
    return finish(im, 32, 32)


def glyph_shelf():
    """Image Shelf: stacked visual tray of captured cards."""
    im, d = canvas(32, 32)
    d.rounded_rectangle(s((8.5, 6.5, 23.5, 14.5)), radius=s(2.0), outline=LAVENDER + (155,), width=int(s(1.8)))
    d.rounded_rectangle(s((6.5, 12.5, 25.5, 20.5)), radius=s(2.0), fill=(0, 0, 0, 0))
    d.rounded_rectangle(s((6.5, 12.5, 25.5, 20.5)), radius=s(2.0), outline=LAVENDER, width=int(s(2.0)))
    rounded_line(d, [(7.5, 24.5), (24.5, 24.5)], 2.4, LAVENDER)
    return finish(im, 32, 32)


def glyph_more():
    """More tools overflow: three balanced circular dots."""
    im, d = canvas(32, 32)
    for cx in (9.0, 16.0, 23.0):
        d.ellipse(s((cx - 2.1, 13.9, cx + 2.1, 18.1)), fill=LAVENDER)
    return finish(im, 32, 32)


def eccentric_logo_badge(size=96):
    """Distinct Eccentric app/tray logo: preserves Basic's Palatino Di/Sh camera mark and adds a crisp Blush/Grape spark badge."""
    base_path = os.path.join(ASSETS, "logo.png")
    if os.path.isfile(base_path):
        base = Image.open(base_path).convert("RGBA").resize((size * 4, size * 4), Image.LANCZOS)
    else:
        base = camera_logo(size * 4, GRAPE, (255, 255, 255))
    d = ImageDraw.Draw(base)
    w = size * 4
    # Top-right circular badge (Blush ring + deep Charcoal core + 4-point Lavender spark)
    r = int(w * 0.21)
    cx = int(w * 0.78)
    cy = int(w * 0.22)
    d.ellipse([cx - r - 6, cy - r - 6, cx + r + 6, cy + r + 6], fill=DARK_BG + (255,))
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=BLUSH + (255,))
    sr = r * 0.62
    ir = r * 0.22
    spark = [
        (cx, cy - sr), (cx + ir, cy - ir),
        (cx + sr, cy), (cx + ir, cy + ir),
        (cx, cy + sr), (cx - ir, cy + ir),
        (cx - sr, cy), (cx - ir, cy - ir),
    ]
    d.polygon(spark, fill=DARK_BG + (255,))
    return base.resize((size, size), Image.LANCZOS)


ICO_SIZES = [16, 24, 32, 48, 256]


def _zopfli_png_bytes(png_bytes):
    import shutil
    import subprocess
    import tempfile
    zopfli = shutil.which("zopflipng")
    if not zopfli:
        return png_bytes
    fd1, p1 = tempfile.mkstemp(suffix=".png")
    p2 = p1 + ".out.png"
    try:
        with os.fdopen(fd1, "wb") as f:
            f.write(png_bytes)
        subprocess.run(
            [zopfli, "-y", "--filters=0me", p1, p2],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=True,
        )
        with open(p2, "rb") as f:
            out = f.read()
        return out if len(out) < len(png_bytes) else png_bytes
    except Exception:
        return png_bytes
    finally:
        for p in (p1, p2):
            if os.path.exists(p):
                try:
                    os.unlink(p)
                except OSError:
                    pass


def _iter_pixels(im):
    fn = getattr(im, "get_flattened_data", None)
    return fn() if fn is not None else im.getdata()


def _encode_png8_trns(im_rgba):
    import io
    px = list(_iter_pixels(im_rgba))
    uniq = sorted(set(px), key=lambda c: (c[3], c[0], c[1], c[2]))
    if len(uniq) > 256:
        return None
    pal = []
    trns = bytearray()
    idx_map = {}
    for i, (r, g, b, a) in enumerate(uniq):
        idx_map[(r, g, b, a)] = i
        pal.extend([r, g, b])
        trns.append(a)
    while len(pal) < 768:
        pal.append(0)
    p_im = Image.new("P", im_rgba.size)
    p_im.putpalette(pal)
    p_im.putdata([idx_map[c] for c in px])
    buf = io.BytesIO()
    p_im.save(buf, format="PNG", optimize=True, transparency=bytes(trns))
    return buf.getvalue()


def save_optimized_png(im, path, monochrome_rgb=None):
    """Saves an RGBA image as the smallest lossless PNG (PNG8+tRNS for monochrome glyphs,
    full lossless RGBA for multi-color logos) and applies zopflipng when available."""
    import io
    rgba = im.convert("RGBA")
    if monochrome_rgb is not None:
        r0, g0, b0 = monochrome_rgb
        # Single-color toolbar glyphs are conceptually pure monochrome RGB with supersampled alpha;
        # canonicalizing visible pixels removes Lanczos straight-RGB halo ringing and enables lossless PNG8+tRNS.
        px = [(r0, g0, b0, a) if a > 0 else (0, 0, 0, 0) for (_, _, _, a) in _iter_pixels(rgba)]
        rgba = Image.new("RGBA", rgba.size)
        rgba.putdata(px)

    buf = io.BytesIO()
    rgba.save(buf, format="PNG", optimize=True)
    best = _zopfli_png_bytes(buf.getvalue())

    cand8 = _encode_png8_trns(rgba)
    if cand8 is not None:
        cand8 = _zopfli_png_bytes(cand8)
        if len(cand8) < len(best):
            best = cand8

    with open(path, "wb") as f:
        f.write(best)
    return len(best)


def _encode_ico_dib32(im_rgba):
    """Encodes a 32-bit BGRA BMP/DIB ICO frame (BITMAPINFOHEADER + bottom-up XOR + 1bpp AND mask).
    Required for <256px frames so .NET Framework 4.8 System.Drawing.Icon.ToBitmap()/BmpFrame()
    never overreads PNG payloads."""
    import struct
    im = im_rgba.convert("RGBA")
    w, h = im.size
    hdr = struct.pack("<IIIHHIIIIII", 40, w, h * 2, 1, 32, 0, w * h * 4, 0, 0, 0, 0)
    px = im.tobytes("raw", "BGRA")
    row_bytes = w * 4
    xor_rows = b"".join(px[y * row_bytes:(y + 1) * row_bytes] for y in range(h - 1, -1, -1))
    and_stride = ((w + 31) // 32) * 4
    and_mask = bytearray(and_stride * h)
    for y in range(h):
        src_y = h - 1 - y
        for x in range(w):
            if px[(src_y * w + x) * 4 + 3] == 0:
                and_mask[y * and_stride + (x >> 3)] |= (0x80 >> (x & 7))
    return hdr + xor_rows + bytes(and_mask)


def _decode_ico_frame(raw):
    """Decodes either a PNG or 32-bit BGRA DIB ICO payload back to an RGBA PIL Image."""
    import io
    import struct
    if raw[:4] == b"\x89PNG":
        return Image.open(io.BytesIO(raw)).convert("RGBA")
    hdr_sz, w, h2, _, bpp = struct.unpack_from("<IIIHH", raw, 0)
    h = abs(h2) // 2
    if bpp != 32:
        raise ValueError("Unsupported ICO DIB bpp: %d" % bpp)
    xor_data = raw[hdr_sz:hdr_sz + w * h * 4]
    row_bytes = w * 4
    top_down = b"".join(xor_data[y * row_bytes:(y + 1) * row_bytes] for y in range(h - 1, -1, -1))
    return Image.frombytes("RGBA", (w, h), top_down, "raw", "BGRA")


def _encode_ico_256_png(im_rgba):
    """Encodes the 256x256 Vista+/Win11 Shell PNG frame compactly via 1D GRAPE->WHITE + alpha
    palette projection (imperceptible <=1/255 step) + zopflipng, keeping PNG8+tRNS if smaller."""
    import io
    rgba = im_rgba.convert("RGBA")
    buf = io.BytesIO()
    rgba.save(buf, format="PNG", optimize=True)
    best = _zopfli_png_bytes(buf.getvalue())

    gr, gg, gb = GRAPE
    dr, dg, db = 255 - gr, 255 - gg, 255 - gb
    den = float(dr * dr + dg * dg + db * db)
    proj = []
    for r, g, b, a in _iter_pixels(rgba):
        if a == 0:
            proj.append((0, 0, 0, 0))
        elif a < 255:
            aq = min(254, max(1, (a + 1) & ~1))
            proj.append((gr, gg, gb, aq))
        else:
            t = ((r - gr) * dr + (g - gg) * dg + (b - gb) * db) / den
            if t < 0.0:
                t = 0.0
            elif t > 1.0:
                t = 1.0
            tf = round(t * 127.0) / 127.0
            proj.append((int(round(gr + dr * tf)), int(round(gg + dg * tf)), int(round(gb + db * tf)), 255))
    im_proj = Image.new("RGBA", rgba.size)
    im_proj.putdata(proj)
    cand8 = _encode_png8_trns(im_proj)
    if cand8 is not None:
        cand8 = _zopfli_png_bytes(cand8)
        if len(cand8) < len(best):
            best = cand8
    return best


def save_optimized_ico(frames_by_size, path):
    """Writes a .NET Framework 4.8 & Windows 10/11-safe ICO:
    32-bit BGRA DIB for 16/24/32/48px frames + zopfli-compressed PNG for 256x256."""
    import struct
    ordered = sorted(frames_by_size.items(), key=lambda kv: kv[0])
    encoded = []
    for sz, payload in ordered:
        im = payload if isinstance(payload, Image.Image) else _decode_ico_frame(payload)
        if sz >= 256:
            raw = _encode_ico_256_png(im)
        else:
            raw = _encode_ico_dib32(im)
        encoded.append((sz, raw))

    count = len(encoded)
    header = struct.pack("<HHH", 0, 1, count)
    offset = 6 + count * 16
    entries = bytearray()
    blobs = bytearray()
    for sz, raw in encoded:
        dim = 0 if sz >= 256 else sz
        entries.extend(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(raw), offset))
        blobs.extend(raw)
        offset += len(raw)

    with open(path, "wb") as f:
        f.write(header)
        f.write(entries)
        f.write(blobs)
    return len(header) + len(entries) + len(blobs)


def optimize_existing_assets():
    """Re-optimizes checked-in assets/*.png, assets/eccentric/*.png, and assets/app.ico
    in parallel without requiring Windows fonts to regenerate artwork."""
    import struct
    from concurrent.futures import ThreadPoolExecutor

    targets = []
    for fn in sorted(os.listdir(ASSETS)):
        if fn.endswith(".png"):
            mono = None if "logo" in fn else LAVENDER
            targets.append((os.path.join(ASSETS, fn), mono))
    ecc_dir = os.path.join(ASSETS, "eccentric")
    if os.path.isdir(ecc_dir):
        for fn in sorted(os.listdir(ecc_dir)):
            if fn.endswith(".png"):
                mono = None if "logo" in fn else LAVENDER
                targets.append((os.path.join(ecc_dir, fn), mono))

    def _opt_one(item):
        path, mono = item
        before = os.path.getsize(path)
        im = Image.open(path).convert("RGBA")
        after = save_optimized_png(im, path, monochrome_rgb=mono)
        return (os.path.relpath(path, ASSETS), before, after)

    with ThreadPoolExecutor(max_workers=8) as ex:
        results = list(ex.map(_opt_one, targets))

    tot_before = sum(r[1] for r in results)
    tot_after = sum(r[2] for r in results)
    print("optimized %d PNGs: %d B -> %d B (-%d B)" % (len(results), tot_before, tot_after, tot_before - tot_after))

    ico_path = os.path.join(ASSETS, "app.ico")
    if os.path.isfile(ico_path):
        ico_before = os.path.getsize(ico_path)
        with open(ico_path, "rb") as f:
            data = f.read()
        _, _, cnt = struct.unpack_from("<HHH", data, 0)
        keep = {}
        for i in range(cnt):
            w, h, _, _, _, _, sz, off = struct.unpack_from("<BBBBHHII", data, 6 + i * 16)
            dim = w or 256
            if dim in ICO_SIZES:
                keep[dim] = _decode_ico_frame(data[off:off + sz])
        ico_after = save_optimized_ico(keep, ico_path)
        print("optimized app.ico (%d frames): %d B -> %d B (-%d B)" % (len(keep), ico_before, ico_after, ico_before - ico_after))


def build_eccentric_assets():
    ecc_dir = os.path.join(ASSETS, "eccentric")
    os.makedirs(ecc_dir, exist_ok=True)
    out = lambda name: os.path.join(ecc_dir, name)

    save_optimized_png(eccentric_logo_badge(96), out("eccentric-logo.png"), monochrome_rgb=None)

    ecc_glyphs = {
        "tool-highlight": glyph_highlight(),
        "tool-step": glyph_step(),
        "tool-spotlight": glyph_spotlight(),
        "tool-redact": glyph_redact(),
        "tool-blur": glyph_blur(),
        "tool-eraser": glyph_eraser(),
        "tool-eyedropper": glyph_eyedropper(),
        "action-pin": glyph_pin(),
        "action-beautify": glyph_beautify(),
        "action-ocr": glyph_ocr(),
        "action-scroll": glyph_scroll(),
        "action-record": glyph_record(),
        "action-shelf": glyph_shelf(),
        "action-more": glyph_more(),
    }
    for name, im in ecc_glyphs.items():
        save_optimized_png(im, out(name + ".png"), monochrome_rgb=LAVENDER)
    print("wrote", len(ecc_glyphs) + 1, "Eccentric assets to", os.path.normpath(ecc_dir))


def main():
    import sys
    if "--optimize-existing" in sys.argv:
        optimize_existing_assets()
        return
    eccentric_only = "--eccentric-only" in sys.argv
    if eccentric_only:
        build_eccentric_assets()
        return

    os.makedirs(ASSETS, exist_ok=True)
    os.makedirs(DOC_IMAGES, exist_ok=True)
    out = lambda name: os.path.join(ASSETS, name)
    doc = lambda name: os.path.join(DOC_IMAGES, name)

    save_optimized_png(camera_logo(96, GRAPE, (255, 255, 255)), out("logo.png"), monochrome_rgb=None)
    save_optimized_png(camera_logo(512, GRAPE, (255, 255, 255)), doc("logo.png"), monochrome_rgb=None)
    save_optimized_png(camera_logo(512, BLUSH, DARK_BG), doc("logo-dark.png"), monochrome_rgb=None)
    save_optimized_png(wordmark(), doc("wordmark.png"), monochrome_rgb=None)
    icon = camera_logo(1024, GRAPE, (255, 255, 255))
    ico_frames = {n: icon.resize((n, n), Image.LANCZOS) for n in ICO_SIZES}
    save_optimized_ico(ico_frames, out("app.ico"))

    glyphs = {
        "tool-rect": glyph_rect(), "tool-oval": glyph_oval(), "tool-line": glyph_line(), "tool-arrow": glyph_arrow(),
        "tool-brush": glyph_brush(), "tool-pixelate": glyph_pixelate(),
        "tool-text": glyph_text(), "action-undo": glyph_undo(), "action-close": glyph_close(),
        "action-copy": glyph_copy(), "action-save": glyph_save(),
        "pen-1": glyph_pen(3), "pen-2": glyph_pen(6.5), "pen-3": glyph_pen(11), "action-saveas": glyph_folder(), "action-gear": glyph_gear(),
    }
    for name, im in glyphs.items():
        save_optimized_png(im, out(name + ".png"), monochrome_rgb=LAVENDER)
    print("wrote", len(glyphs) + 2, "files to", os.path.normpath(ASSETS), "and 3 to", os.path.normpath(DOC_IMAGES))
    build_eccentric_assets()


if __name__ == "__main__":
    main()
