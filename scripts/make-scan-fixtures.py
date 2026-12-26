"""
Draws sudoku puzzles on newspaper and photographs them, badly, for the scanner (docs/ar-plan.md, M1).

Each picture is a greyscale PGM and a JSON of what is on the paper: the grid's corners in the
picture, the printed clues, the handwritten entries and which cells carry pencil marks. PGM because
the tests and the cell extractor read it in ten lines with no image library.

The camera is simulated rather than skipped, because the reader is only as good as the pictures it
learned from: a perspective tilt, a page that bows, light that falls off across the sheet and a
shadow, focus blur, sensor noise and JPEG's blocks, at grid sizes from a webcam's twenty pixels a
cell to a phone photo's ninety. The puzzle is newspaper-like on purpose — a sans-serif clue font, a
heavy border and block lines, neighbouring puzzles and columns of text half in frame, and the other
side of the page showing through — because that is what the acceptance set is.

Run from the repository root:

    python scripts/make-scan-fixtures.py                     the committed test fixtures
    python scripts/make-scan-fixtures.py --train 600 --out D training pictures, into D — most of them
                                                             handwritten with EMNIST, once
                                                             scripts/fetch-emnist.py has fetched it
    python scripts/make-scan-fixtures.py --acceptance        the acceptance set as PGM, for the tests

The committed fixtures are drawn from a fixed seed, so running it again rewrites the same files.
Fonts are Windows's; a font that is missing is skipped, and so is a machine with none of them.
"""
import argparse
import io
import json
import math
import os
import random
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont, ImageOps

FONTS = os.path.join(os.environ.get('WINDIR', 'C:/Windows'), 'Fonts')
FIXTURES = 'ui/apps/ui-app/src/scan/fixtures'
SCANS = 'Resources/scans'
# What the reader reads at: the long side of the frame cells are cut from (read.ts, READ_LONG_SIDE).
READ_LONG_SIDE = 1280

# Upright faces a newspaper might set its clues in, Helvetica's stand-ins counted twice.
PRINT_FONTS = [
    'arial.ttf', 'arial.ttf', 'arialbd.ttf', 'ARIALN.TTF', 'ARIALNB.TTF', 'micross.ttf',
    'calibri.ttf', 'calibrib.ttf', 'segoeui.ttf', 'segoeuib.ttf', 'seguisb.ttf', 'tahoma.ttf',
    'tahomabd.ttf', 'verdana.ttf', 'verdanab.ttf', 'trebuc.ttf', 'trebucbd.ttf', 'bahnschrift.ttf',
    'GOTHIC.TTF', 'GOTHICB.TTF', 'framd.ttf', 'FRABK.TTF', 'FRADM.TTF', 'GIL_____.TTF', 'LSANS.TTF',
    'corbel.ttf', 'corbelb.ttf', 'candara.ttf', 'times.ttf', 'timesbd.ttf', 'georgia.ttf',
    'georgiab.ttf', 'pala.ttf', 'BOOKOS.TTF', 'CENTURY.TTF', 'consola.ttf', 'LatoWeb-Regular.ttf',
    'LatoWeb-Bold.ttf', 'ROCK.TTF', 'TCM_____.TTF', 'ebrima.ttf', 'gadugi.ttf', 'cambria.ttc',
]
# Faces that pass for somebody's hand, which the reader has to learn are not clues.
HAND_FONTS = [
    'Inkfree.ttf', 'segoepr.ttf', 'segoeprb.ttf', 'segoesc.ttf', 'segoescb.ttf', 'BRADHITC.TTF',
    'LHANDW.TTF', 'ITCKRIST.TTF', 'MISTRAL.TTF', 'VINERITC.TTF', 'GIGI.TTF', 'JUICE___.TTF',
    'TEMPSITC.TTF', 'PRISTINA.TTF', 'MATURASC.TTF', 'PALSCRI.TTF', 'BRUSHSCI.TTF', 'SCRIPTBL.TTF',
    'FREESCPT.TTF', 'Gabriola.ttf',
]
TEXT_FONTS = ['times.ttf', 'georgia.ttf', 'arial.ttf', 'cambria.ttc', 'pala.ttf']
# Real handwriting, when `scripts/fetch-emnist.py` has fetched it: most pages are written with it,
# the rest with the fonts above, which keeps the hands the fonts cover in the mix.
EMNIST = '.run/emnist/digits.npz'
EMNIST_HAND = 'emnist'
STROKES_HAND = 'strokes'
# What each page is written in, when EMNIST is there: its American hands, the European ones drawn as
# strokes below, and the fonts for the rest.
EMNIST_SHARE = 0.45
STROKES_SHARE = 0.35
# Only training pictures are written with it: the committed fixtures draw the same without it.
use_emnist = False

CELL = 96            # a cell's side on the drawn page, in pixels
GRID = 9 * CELL


def available(names):
    found = [n for n in names if os.path.exists(os.path.join(FONTS, n))]
    if not found:
        sys.exit(f'None of these fonts are in {FONTS}: {", ".join(names[:4])}…')
    return found


def font(name, size):
    return ImageFont.truetype(os.path.join(FONTS, name), max(4, int(size)))


# ---------------------------------------------------------------------------------------------
# The puzzle
# ---------------------------------------------------------------------------------------------

def solution(rng):
    """A completed grid: the textbook pattern, its bands, rows, stacks, columns and digits shuffled."""
    def shuffled_axis():
        bands = rng.sample(range(3), 3)
        return [b * 3 + r for b in bands for r in rng.sample(range(3), 3)]
    rows, cols = shuffled_axis(), shuffled_axis()
    digits = rng.sample(range(1, 10), 9)
    return [[digits[(r * 3 + r // 3 + c) % 9] for c in cols] for r in rows]


def clue_mask(rng):
    """A newspaper's clue pattern: symmetric under a half turn, 22 to 36 clues."""
    target = rng.randint(22, 36)
    mask = [False] * 81
    cells = rng.sample(range(41), 41)
    count = 0
    for i in cells:
        if count >= target:
            break
        mask[i] = mask[80 - i] = True
        count += 1 if i == 40 else 2
    return mask


# ---------------------------------------------------------------------------------------------
# The page
# ---------------------------------------------------------------------------------------------

def draw_grid(draw, x0, y0, rng, ink, weights):
    thin, block, border = weights
    for k in range(10):
        width = border if k in (0, 9) else block if k % 3 == 0 else thin
        at = k * CELL
        draw.line([(x0 + at, y0 - border / 2), (x0 + at, y0 + GRID + border / 2)], fill=ink, width=width)
        draw.line([(x0 - border / 2, y0 + at), (x0 + GRID + border / 2, y0 + at)], fill=ink, width=width)


def draw_text_column(draw, box, rng, ink):
    """Lines of made-up words, the size of newsprint against the grid."""
    x0, y0, x1, y1 = box
    face = font(rng.choice(TEXT_FONTS), CELL * rng.uniform(0.18, 0.3))
    step = face.size * 1.35
    # Measured once: measuring every line as it grows is most of what drawing a page costs.
    letters = int((x1 - x0) / max(1.0, draw.textlength('abcdefghijklmnopqrstuvwxyz ', font=face) / 27))
    y = y0
    while y < y1:
        line = ''
        while len(line) < letters:
            line += ''.join(rng.choice('abcdefghijklmnopqrstuvwxyzäöü') for _ in range(rng.randint(2, 9))) + ' '
        draw.text((x0, y), line[:letters].strip(), fill=ink, font=face)
        y += step


def glyph(char, face, size, angle=0.0, shear=0.0, thicken=0):
    """One character drawn on its own transparent tile, turned and sheared, as an alpha mask."""
    tile = int(size * 3)
    layer = Image.new('L', (tile, tile), 0)
    ImageDraw.Draw(layer).text((tile / 2, tile / 2), char, fill=255, font=face, anchor='mm')
    if thicken:
        layer = layer.filter(ImageFilter.MaxFilter(thicken * 2 + 1))
    if shear:
        layer = layer.transform(layer.size, Image.AFFINE, (1, shear, -shear * tile / 2, 0, 1, 0), Image.BICUBIC)
    if angle:
        layer = layer.rotate(angle, Image.BICUBIC)
    return layer


def stamp(page, mask, cx, cy, level):
    """Darkens the page towards `level` through `mask`, centred at (cx, cy) — ink on paper."""
    x = int(round(cx - mask.width / 2))
    y = int(round(cy - mask.height / 2))
    region = page.crop((x, y, x + mask.width, y + mask.height))
    inked = Image.composite(Image.new('L', mask.size, level), region, mask)
    page.paste(Image.fromarray(np.minimum(np.asarray(region), np.asarray(inked))), (x, y))


def glyph_height(face):
    box = face.getbbox('8', anchor='mm')
    return box[3] - box[1]


_emnist = None


def emnist():
    """EMNIST's digits by label, as `scripts/fetch-emnist.py` keeps them, or None when not fetched."""
    global _emnist
    if not use_emnist:
        return None
    if _emnist is None:
        if os.path.exists(EMNIST):
            data = np.load(EMNIST)
            images, labels = data['images'], data['labels']
            _emnist = (images, {d: np.flatnonzero(labels == d) for d in range(1, 10)})
        else:
            _emnist = False
    return _emnist or None


def bezier(points, steps=16):
    """Points along a Bézier curve of any degree through its control points, de Casteljau's way."""
    out = []
    for k in range(steps + 1):
        t = k / steps
        p = list(points)
        while len(p) > 1:
            p = [((1 - t) * a[0] + t * b[0], (1 - t) * a[1] + t * b[1]) for a, b in zip(p, p[1:])]
        out.append(p[0])
    return out


def ring(cx, cy, rx, ry, start=0.0, sweep=360.0, steps=24):
    return [(cx + rx * math.cos(math.radians(start + sweep * k / steps)),
             cy + ry * math.sin(math.radians(start + sweep * k / steps))) for k in range(steps + 1)]


# How the digits are written where this app is used, as strokes in a box one tall and about 0.65
# wide, y downwards — several ways each, because one person settles on one and the next on another.
# EMNIST was written in America, where none of the first three is how a 1, a 3 or a 7 is written: a
# 1 with a long flag, a 3 with a flat top, a 7 crossed, which the reader otherwise takes for a 7, a
# 5 and a 9 or a 1.
EUROPEAN = {
    1: [
        lambda: [[(0.05, 0.38), (0.5, 0.0), (0.5, 1.0)]],
        lambda: [[(0.15, 0.28), (0.5, 0.0), (0.45, 1.0)]],
        lambda: [[(0.05, 0.38), (0.5, 0.0), (0.5, 1.0)], [(0.2, 1.0), (0.8, 1.0)]],
    ],
    2: [
        lambda: [bezier([(0.05, 0.25), (0.25, -0.12), (0.95, 0.0), (0.6, 0.55), (0.05, 1.0)]), [(0.05, 1.0), (0.95, 0.98)]],
        lambda: [bezier([(0.08, 0.2), (0.5, -0.15), (1.0, 0.25), (0.05, 1.0)]), [(0.05, 1.0), (0.3, 0.9), (0.95, 1.0)]],
    ],
    3: [
        lambda: [[(0.08, 0.02), (0.9, 0.0), (0.35, 0.42)], bezier([(0.35, 0.42), (1.15, 0.4), (0.9, 1.15), (0.05, 0.88)])],
        lambda: [bezier([(0.08, 0.15), (0.5, -0.12), (1.0, 0.2), (0.35, 0.47)]),
                 bezier([(0.35, 0.47), (1.15, 0.5), (0.9, 1.15), (0.05, 0.85)])],
    ],
    4: [
        lambda: [[(0.6, 0.0), (0.05, 0.66), (0.98, 0.66)], [(0.72, 0.3), (0.7, 1.0)]],
        lambda: [[(0.25, 0.0), (0.08, 0.6), (0.95, 0.6)], [(0.72, 0.15), (0.72, 1.0)]],
    ],
    5: [
        lambda: [[(0.9, 0.0), (0.2, 0.02), (0.12, 0.45)], bezier([(0.12, 0.45), (1.1, 0.25), (1.0, 1.15), (0.05, 0.9)])],
        lambda: [[(0.2, 0.02), (0.12, 0.45)], bezier([(0.12, 0.45), (1.1, 0.25), (1.0, 1.15), (0.05, 0.9)]),
                 [(0.2, 0.02), (0.92, 0.0)]],
    ],
    6: [
        lambda: [bezier([(0.85, 0.02), (0.1, 0.15), (0.0, 0.9), (0.5, 1.0)]), ring(0.5, 0.73, 0.38, 0.27, 180, 360)],
        lambda: [bezier([(0.7, 0.0), (0.15, 0.4), (0.1, 0.8)]), ring(0.47, 0.75, 0.37, 0.25, 160, 360)],
    ],
    7: [
        lambda: [[(0.05, 0.05), (0.95, 0.0), (0.35, 1.0)], [(0.3, 0.52), (0.85, 0.5)]],
        lambda: [[(0.05, 0.2), (0.05, 0.02), (0.95, 0.0), (0.4, 1.0)], [(0.32, 0.5), (0.88, 0.48)]],
        lambda: [[(0.05, 0.05), (0.95, 0.0), (0.4, 1.0)]],
    ],
    8: [
        lambda: [ring(0.5, 0.25, 0.32, 0.24, 90, 360), ring(0.5, 0.72, 0.4, 0.28, -90, 360)],
        lambda: [ring(0.56, 0.24, 0.27, 0.22, 120, 360), ring(0.45, 0.72, 0.4, 0.28, -60, 360)],
    ],
    9: [
        lambda: [ring(0.48, 0.28, 0.38, 0.27, 0, 360), [(0.86, 0.28), (0.78, 1.0)]],
        lambda: [ring(0.5, 0.28, 0.38, 0.27, 0, 360), bezier([(0.88, 0.28), (0.9, 0.8), (0.4, 1.05)])],
    ],
}


def european_hand(rng):
    """A writer of European digits: one way of writing each, one pen, one slant of their own."""
    return {'kind': STROKES_HAND,
            'styles': {d: rng.randrange(len(EUROPEAN[d])) for d in EUROPEAN},
            'width': rng.uniform(0.06, 0.15),
            'aspect': rng.uniform(0.5, 0.8)}


def stroked(rng, hand, digit, size):
    """A digit drawn as the strokes of `hand`'s way of writing it, each point nudged by the hand's
    unsteadiness, at four times the size and brought down so its edge is smooth."""
    up = 4
    tall = size * up
    wide = tall * hand['aspect']
    pad = int(tall * 0.3)
    image = Image.new('L', (int(wide + 2 * pad), int(tall + 2 * pad)), 0)
    draw = ImageDraw.Draw(image)
    width = max(2, int(round(tall * hand['width'] * rng.uniform(0.85, 1.15))))
    for line in EUROPEAN[digit][hand['styles'][digit]]():
        # A straight stroke's few points are each placed a little off; a curve's many are moved
        # together, a stroke at a time, or the curve would shiver.
        shake = 0.035 if len(line) <= 4 else 0.006
        ox, oy = rng.uniform(-0.03, 0.03), rng.uniform(-0.03, 0.03)
        points = [(pad + (x + ox + rng.uniform(-shake, shake)) * wide, pad + (y + oy + rng.uniform(-shake, shake)) * tall)
                  for x, y in line]
        draw.line(points, fill=255, width=width, joint='curve')
        r = width / 2
        for x, y in (points[0], points[-1]):
            draw.ellipse([x - r, y - r, x + r, y + r], fill=255)
    image = image.resize((max(1, image.width // up), max(1, image.height // up)), Image.BOX)
    box = image.getbbox()
    return image.crop(box) if box else image


def written(rng, hand, digit, size, angle=0.0, shear=0.0):
    """A digit in somebody's hand, `size` pixels tall, as an alpha mask on its own tile: one of
    EMNIST's, or drawn as a European hand's strokes, or set in a handwriting font."""
    if isinstance(hand, dict):
        stroke = stroked(rng, hand, digit, size)
        tile = int(size * 3)
        layer = Image.new('L', (tile, tile), 0)
        layer.paste(stroke, ((tile - stroke.width) // 2, (tile - stroke.height) // 2))
        if shear:
            layer = layer.transform(layer.size, Image.AFFINE, (1, shear, -shear * tile / 2, 0, 1, 0), Image.BICUBIC)
        if angle:
            layer = layer.rotate(angle, Image.BICUBIC)
        return layer

    if hand != EMNIST_HAND:
        face = font(hand, size)
        face = font(hand, size * size / max(1, glyph_height(face)))
        return glyph(str(digit), face, size, angle, shear, rng.choice([0, 0, 1, 2]))

    images, by_digit = emnist()
    choices = by_digit[digit]
    sample = images[int(choices[rng.randrange(len(choices))])]
    ys, xs = np.nonzero(sample > 40)
    crop = sample[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    k = size / crop.shape[0]
    stroke = Image.fromarray(crop).resize((max(1, round(crop.shape[1] * k)), max(1, round(size))), Image.BICUBIC)
    # A scan's soft edge made back into ink's.
    stroke = stroke.point(lambda v: max(0, min(255, (v - 50) * 2)))
    # EMNIST's stroke is about an eighth of the digit's height, a felt tip's; a pen is finer, a
    # marker is not, so it is thinned at random where there are pixels to spare — and half the time
    # not at all, since the people this is for write their entries in firm pen.
    thin = rng.choice([0, 0, 1, 2]) if size >= 60 else rng.choice([0, 0, 1]) if size >= 36 else 0
    if thin:
        stroke = stroke.filter(ImageFilter.MinFilter(thin * 2 + 1))
    tile = int(size * 3)
    layer = Image.new('L', (tile, tile), 0)
    layer.paste(stroke, ((tile - stroke.width) // 2, (tile - stroke.height) // 2))
    if shear:
        layer = layer.transform(layer.size, Image.AFFINE, (1, shear, -shear * tile / 2, 0, 1, 0), Image.BICUBIC)
    if angle:
        layer = layer.rotate(angle, Image.BICUBIC)
    return layer


def draw_marks(page, rng, hand, cx, cy, style, level):
    """Pencil marks in one cell: small digits where a solver notes candidates, either each in its own
    place on a keypad of nine, or written along the top of the cell."""
    size = CELL * rng.uniform(0.17, 0.3)
    digits = sorted(rng.sample(range(1, 10), rng.randint(1, 5)))
    if style == 'keypad':
        for d in digits:
            mx = cx + ((d - 1) % 3 - 1) * CELL * rng.uniform(0.26, 0.33)
            my = cy + ((d - 1) // 3 - 1) * CELL * rng.uniform(0.26, 0.33)
            stamp(page, written(rng, hand, d, size, rng.uniform(-10, 10)), mx, my, level)
    else:
        step = size * rng.uniform(0.6, 0.85)
        x = cx - CELL * rng.uniform(0.3, 0.38)
        y = cy - CELL * rng.uniform(0.28, 0.36)
        for k, d in enumerate(digits):
            if k == 4:
                x, y = cx - CELL * 0.34, y + size
            stamp(page, written(rng, hand, d, size, rng.uniform(-10, 10)), x, y, level)
            x += step


def draw_board(rng, kind=None):
    """A page with a puzzle on it; what is where, in page pixels."""
    margin = int(GRID * rng.uniform(0.35, 0.9))
    width = height = GRID + 2 * margin
    paper = rng.randint(185, 245)
    page = Image.new('L', (width, height), paper)
    draw = ImageDraw.Draw(page)
    x0 = y0 = margin
    ink = rng.randint(0, 60)
    weights = (rng.randint(1, 3), rng.randint(3, 7), rng.randint(4, 10))

    # The other side of the page, faintly, and whatever shares this side with the puzzle.
    back = Image.new('L', (width, height), 0)
    draw_text_column(ImageDraw.Draw(back), (0, 0, width, height), rng, 255)
    back = ImageOps.mirror(back).filter(ImageFilter.GaussianBlur(CELL * 0.02))
    page = Image.composite(Image.new('L', page.size, paper - rng.randint(4, 22)), page, back)
    draw = ImageDraw.Draw(page)
    if rng.random() < 0.6:
        side = rng.choice(['left', 'right'])
        gap = int(GRID * rng.uniform(0.15, 0.35))
        nx = x0 - GRID - gap if side == 'left' else x0 + GRID + gap
        draw_grid(draw, nx, y0 + rng.randint(-CELL, CELL), rng, ink, weights)
        neighbour = solution(rng)
        face = font(rng.choice(available(PRINT_FONTS)), CELL * 0.6)
        for i in range(81):
            if rng.random() < 0.35:
                draw.text((nx + (i % 9 + 0.5) * CELL, y0 + (i // 9 + 0.5) * CELL), str(neighbour[i // 9][i % 9]),
                          fill=ink, font=face, anchor='mm')
    if rng.random() < 0.6:
        draw_text_column(draw, (x0, 8, x0 + GRID, y0 - CELL * 0.6), rng, ink)
        draw_text_column(draw, (x0, y0 + GRID + CELL * 0.6, x0 + GRID, height - 8), rng, ink)

    draw_grid(draw, x0, y0, rng, ink, weights)

    answer = solution(rng)
    mask = clue_mask(rng)
    kind = kind or rng.choices(['empty', 'partial', 'completed'], [0.35, 0.4, 0.25])[0]
    print_face = rng.choice(available(PRINT_FONTS))
    face = font(print_face, CELL * 0.6)
    face = font(print_face, CELL * 0.6 * CELL * rng.uniform(0.42, 0.66) / max(1, glyph_height(face)))
    clues = ['.'] * 81
    for i in range(81):
        if not mask[i]:
            continue
        clues[i] = str(answer[i // 9][i % 9])
        cx = x0 + (i % 9 + 0.5 + rng.uniform(-0.03, 0.03)) * CELL
        cy = y0 + (i // 9 + 0.5 + rng.uniform(-0.03, 0.03)) * CELL
        draw.text((cx, cy), clues[i], fill=ink, font=face, anchor='mm')

    # One writer to a page: one hand, one pen. Real hands from EMNIST where they have been fetched —
    # each digit a different person's, which is more variety than one page ever has, and the point.
    pick = rng.random()
    if emnist() and pick < EMNIST_SHARE:
        hand = EMNIST_HAND
    elif emnist() and pick < EMNIST_SHARE + STROKES_SHARE:
        hand = european_hand(rng)
    else:
        hand = rng.choice(available(HAND_FONTS))
    pen = rng.randint(10, 150)
    fill = {'empty': 0.0, 'partial': rng.uniform(0.1, 0.7), 'completed': 1.0}[kind]
    entries = ['.'] * 81
    marks = ['.'] * 81
    tape = rng.random() < 0.2
    # How much this solver pencils in: some never do, some note candidates in half the grid, and a
    # finished board can keep the marks its entries were written over.
    pencilled = 0.0 if rng.random() < 0.25 else rng.uniform(0.1, 0.55)
    if kind == 'completed':
        pencilled *= 0.3
    pencil = min(215, pen + rng.randint(30, 90))
    mark_style = rng.choice(['keypad', 'keypad', 'corner'])
    for i in range(81):
        if mask[i]:
            continue
        cx = x0 + (i % 9 + 0.5) * CELL
        cy = y0 + (i // 9 + 0.5) * CELL
        if rng.random() < pencilled:
            marks[i] = 'm'
            draw_marks(page, rng, hand, cx, cy, mark_style, pencil)
        if rng.random() < fill:
            digit = answer[i // 9][i % 9] if rng.random() < 0.95 else rng.randint(1, 9)
            entries[i] = str(digit)
            if tape and rng.random() < 0.3:
                w, h = CELL * rng.uniform(0.5, 0.85), CELL * rng.uniform(0.5, 0.85)
                ImageDraw.Draw(page).rectangle([cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2],
                                               fill=min(255, paper + rng.randint(5, 25)))
            size = CELL * rng.uniform(0.55, 0.98)
            mask_ = written(rng, hand, digit, size, rng.uniform(-15, 15), rng.uniform(-0.35, 0.2))
            stamp(page, mask_, cx + CELL * rng.uniform(-0.12, 0.12), cy + CELL * rng.uniform(-0.12, 0.12),
                  pen)

    corners = [(x0, y0), (x0 + GRID, y0), (x0 + GRID, y0 + GRID), (x0, y0 + GRID)]
    border = weights[2] / 2
    outer = [(x - border if k in (0, 3) else x + border, y - border if k < 2 else y + border)
             for k, (x, y) in enumerate(corners)]
    return page, {
        'kind': kind,
        'grid': corners,
        'outer': outer,
        'clues': ''.join(clues),
        'entries': ''.join(entries),
        'marks': ''.join(marks),
        'printFont': print_face,
        'hand': hand['kind'] if isinstance(hand, dict) else hand,
    }


# ---------------------------------------------------------------------------------------------
# The camera
# ---------------------------------------------------------------------------------------------

def homography(src, dst):
    a, b = [], []
    for (x, y), (X, Y) in zip(src, dst):
        a.append([x, y, 1, 0, 0, 0, -x * X, -y * X]); b.append(X)
        a.append([0, 0, 0, x, y, 1, -x * Y, -y * Y]); b.append(Y)
    h = np.linalg.solve(np.array(a, float), np.array(b, float))
    return np.append(h, 1).reshape(3, 3)


def photograph(page, truth, rng, long_side=None):
    """The page through a phone or a webcam: tilted, bowed, unevenly lit, blurred, noisy, JPEG'd."""
    long_side = long_side or rng.choice([720, 800, 960, 1080, 1280, 1280])
    aspect = rng.choice([4 / 3, 16 / 9])
    if rng.random() < 0.5:
        W, H = long_side, int(round(long_side / aspect))
    else:
        W, H = int(round(long_side / aspect)), long_side
    short = min(W, H)

    # Where the grid lands: a fraction of the short side, turned, each corner pushed about.
    side = short * rng.uniform(0.42, 0.88)
    cx = W / 2 + rng.uniform(-1, 1) * (W - side) * 0.3
    cy = H / 2 + rng.uniform(-1, 1) * (H - side) * 0.3
    turn = math.radians(rng.uniform(-25, 25))
    target = []
    for ux, uy in [(-1, -1), (1, -1), (1, 1), (-1, 1)]:
        x = ux * side / 2 + rng.uniform(-0.1, 0.1) * side
        y = uy * side / 2 + rng.uniform(-0.1, 0.1) * side
        target.append((cx + x * math.cos(turn) - y * math.sin(turn), cy + x * math.sin(turn) + y * math.cos(turn)))
    to_frame = homography(truth['grid'], target)
    to_page = np.linalg.inv(to_frame)

    # Blur the page to the size it will be seen at, or the camera would see detail it cannot.
    ratio = GRID / side
    soft = page.filter(ImageFilter.GaussianBlur(max(0.0, ratio * 0.45)))
    src = np.asarray(soft, dtype=np.float32)

    ys, xs = np.mgrid[0:H, 0:W].astype(np.float32)
    pts = np.stack([xs + 0.5, ys + 0.5, np.ones_like(xs)], axis=-1) @ to_page.T
    px = pts[..., 0] / pts[..., 2]
    py = pts[..., 1] / pts[..., 2]
    # The page bows: both pairs of opposite edges, by a few pixels, with the corners where they were.
    gx0, gy0 = truth['grid'][0]
    u = (px - gx0) / GRID
    v = (py - gy0) / GRID
    bow_x = rng.uniform(-0.012, 0.012) * GRID
    bow_y = rng.uniform(-0.012, 0.012) * GRID
    px = px + bow_x * np.sin(np.pi * np.clip(v, 0, 1))
    py = py + bow_y * np.sin(np.pi * np.clip(u, 0, 1))
    frame = bilinear(src, px - 0.5, py - 0.5, rng.randint(30, 140))

    # Light: a slope across the sheet and, sometimes, a soft shadow.
    a = rng.uniform(0.6, 1.0)
    gx, gy = rng.uniform(-0.35, 0.35), rng.uniform(-0.35, 0.35)
    light = a + gx * (xs / W - 0.5) + gy * (ys / H - 0.5)
    if rng.random() < 0.4:
        sx, sy = rng.uniform(0, W), rng.uniform(0, H)
        radius = rng.uniform(0.2, 0.6) * max(W, H)
        light -= rng.uniform(0.15, 0.4) * np.exp(-((xs - sx) ** 2 + (ys - sy) ** 2) / (2 * radius ** 2))
    frame = frame * np.clip(light, 0.25, 1.1)

    image = Image.fromarray(np.clip(frame, 0, 255).astype(np.uint8))
    blur = rng.choice([0, 0.4, 0.7, 1.0, 1.3])
    if blur:
        image = image.filter(ImageFilter.GaussianBlur(blur))
    noisy = np.asarray(image, dtype=np.float32) + np.random.default_rng(rng.randrange(1 << 30)).normal(
        0, rng.uniform(1, 6), (H, W))
    image = Image.fromarray(np.clip(noisy, 0, 255).astype(np.uint8))
    buffer = io.BytesIO()
    image.save(buffer, 'JPEG', quality=rng.randint(45, 92))
    image = Image.open(buffer).convert('L')

    # The corners on the outer edge of the border, where the finder puts them.
    corners = []
    for x, y in truth['outer']:
        p = to_frame @ np.array([x, y, 1.0])
        corners.append([round(p[0] / p[2], 1), round(p[1] / p[2], 1)])
    return image, corners


def bilinear(src, x, y, outside):
    h, w = src.shape
    x0 = np.floor(x).astype(np.int64)
    y0 = np.floor(y).astype(np.int64)
    fx = x - x0
    fy = y - y0
    inside = (x0 >= 0) & (y0 >= 0) & (x0 < w - 1) & (y0 < h - 1)
    x0c = np.clip(x0, 0, w - 2)
    y0c = np.clip(y0, 0, h - 2)
    top = src[y0c, x0c] * (1 - fx) + src[y0c, x0c + 1] * fx
    bottom = src[y0c + 1, x0c] * (1 - fx) + src[y0c + 1, x0c + 1] * fx
    out = top * (1 - fy) + bottom * fy
    return np.where(inside, out, outside)


# ---------------------------------------------------------------------------------------------
# Writing it down
# ---------------------------------------------------------------------------------------------

def write_pgm(path, image):
    with open(path, 'wb') as f:
        f.write(f'P5\n{image.width} {image.height}\n255\n'.encode('ascii'))
        f.write(image.tobytes())


def make(out, count, seed, long_side=None, kinds=None):
    os.makedirs(out, exist_ok=True)
    rng = random.Random(seed)
    for n in range(count):
        kind = kinds[n % len(kinds)] if kinds else None
        page, truth = draw_board(rng, kind)
        image, corners = photograph(page, truth, rng, long_side)
        name = f'{n:04d}'
        write_pgm(os.path.join(out, name + '.pgm'), image)
        record = {
            'photo': name + '.pgm',
            'kind': truth['kind'],
            'corners': corners,
            'clues': truth['clues'],
            'entries': truth['entries'],
            'marks': truth['marks'],
            'printFont': truth['printFont'],
            'hand': truth['hand'],
        }
        with open(os.path.join(out, name + '.json'), 'w') as f:
            json.dump(record, f, indent=1)
        if (n + 1) % 50 == 0:
            print(f'{n + 1} of {count}', flush=True)


def acceptance():
    """The acceptance set's photos as PGM at the read size, beside them in `pgm/`, corners scaled to match."""
    out = os.path.join(SCANS, 'pgm')
    os.makedirs(out, exist_ok=True)
    names = sorted(n[:-5] for n in os.listdir(SCANS) if n.endswith('.json'))
    for name in names:
        with open(os.path.join(SCANS, name + '.json')) as f:
            truth = json.load(f)
        image = ImageOps.exif_transpose(Image.open(os.path.join(SCANS, truth['photo']))).convert('L')
        k = min(1.0, READ_LONG_SIDE / max(image.size))
        if k < 1:
            image = image.resize((round(image.width * k), round(image.height * k)), Image.BOX)
        write_pgm(os.path.join(out, name + '.pgm'), image)
        truth['photo'] = name + '.pgm'
        if truth.get('corners'):
            truth['corners'] = [[round(x * k, 1), round(y * k, 1)] for x, y in truth['corners']]
        truth['marks'] = '.' * 81
        with open(os.path.join(out, name + '.json'), 'w') as f:
            json.dump(truth, f, indent=1)
    print(f'{len(names)} photos written to {out}')


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--train', type=int, help='draw this many training pictures')
    parser.add_argument('--out', help='where the training pictures go')
    parser.add_argument('--seed', type=int, default=1)
    parser.add_argument('--acceptance', action='store_true', help='convert the acceptance set instead')
    parser.add_argument('--no-emnist', action='store_true',
                        help='write training pictures in the handwriting fonts only, even with EMNIST fetched')
    args = parser.parse_args()

    if args.acceptance:
        acceptance()
    elif args.train:
        if not args.out:
            parser.error('--train needs --out')
        global use_emnist
        use_emnist = not args.no_emnist
        make(args.out, args.train, args.seed)
    else:
        # A few of each kind, small enough to commit: the tests' own pictures.
        make(FIXTURES, 6, 20261009, long_side=720, kinds=['empty', 'partial', 'completed'])


if __name__ == '__main__':
    main()
