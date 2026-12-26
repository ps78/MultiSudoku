"""
Draws the player app's icons: a cross of five 3x3 grids, which is the shape this project exists for.

Drawn rather than committed as opaque binary, so that it can be changed by editing numbers and so
the next person can see what it is made of. Run from the repository root:

    python scripts/make-icons.py

Every colour here is solid. Translucent fills would be the obvious way to shade the cells, and they
are a trap: ImageDraw composites or replaces depending on how it was constructed, so an alpha that
looks right in one Pillow version silently punches a hole through the background in another. Mixing
the colours up front means what is drawn is what is stored.
"""
import os
from PIL import Image, ImageDraw

ACCENT = (47, 111, 208)          # --accent from the light theme
WHITE = (255, 255, 255)

OUT = 'ui/apps/ui-app/public'


def mix(a, b, amount):
    """`amount` of b over a, resolved now rather than at composite time."""
    return tuple(round(x + (y - x) * amount) for x, y in zip(a, b))


CELL = mix(ACCENT, WHITE, 0.14)   # the cells, barely lighter than the ground
THIN = mix(ACCENT, WHITE, 0.40)   # between cells
INK = WHITE                       # around each of the five grids


def draw_cross(size, padding_ratio):
    """One icon. `padding_ratio` is the margin a maskable icon needs so nothing is cropped away."""
    scale = 4                                   # drawn large and resampled, for clean thin lines
    big = size * scale
    image = Image.new('RGBA', (big, big), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)

    draw.rounded_rectangle([0, 0, big - 1, big - 1], radius=int(big * 0.22), fill=ACCENT)

    # Seven cells across: three for each arm, sharing the middle three with the centre grid.
    inner = big * (1 - 2 * padding_ratio)
    cell = inner / 7.0
    origin = (big - inner) / 2.0

    def at(col, row):
        return origin + col * cell, origin + row * cell

    def in_figure(col, row):
        return (2 <= col <= 4) or (2 <= row <= 4)

    for row in range(7):
        for col in range(7):
            if not in_figure(col, row):
                continue
            x, y = at(col, row)
            draw.rectangle([x, y, x + cell, y + cell], fill=CELL)

    thin = max(1, round(cell * 0.05))
    thick = max(2, round(cell * 0.14))

    # Thin lines between cells and thick ones around each 3x3 grid: the same distinction the board
    # itself draws, and what makes this read as five overlapping grids rather than as a plus sign.
    for row in range(8):
        for col in range(7):
            if in_figure(col, row) or in_figure(col, row - 1):
                x, y = at(col, row)
                draw.line([x, y, x + cell, y], fill=THIN, width=thin)

    for col in range(8):
        for row in range(7):
            if in_figure(col, row) or in_figure(col - 1, row):
                x, y = at(col, row)
                draw.line([x, y, x, y + cell], fill=THIN, width=thin)

    for gx, gy in [(2, 0), (0, 2), (2, 2), (4, 2), (2, 4)]:
        x0, y0 = at(gx, gy)
        x1, y1 = at(gx + 3, gy + 3)
        draw.rectangle([x0, y0, x1, y1], outline=INK, width=thick)

    return image.resize((size, size), Image.LANCZOS)


def save(image, name, opaque=False):
    path = os.path.join(OUT, name)

    if opaque:
        flat = Image.new('RGB', image.size, ACCENT)
        flat.paste(image, mask=image.split()[3])
        image = flat

    image.save(path, 'PNG', optimize=True)
    print(f'{name}  {os.path.getsize(path)} bytes')


os.makedirs(OUT, exist_ok=True)

# The two Chrome asks for, edge to edge.
save(draw_cross(192, 0.10), 'icon-192.png')
save(draw_cross(512, 0.10), 'icon-512.png')

# Maskable: Android crops to whatever shape the launcher likes, so the figure sits well inside the
# 80% safe zone and the background runs to the edge.
save(draw_cross(512, 0.24), 'icon-maskable-512.png')

# iOS neither masks nor composites transparency, so this one is flattened onto the accent.
save(draw_cross(180, 0.10), 'apple-touch-icon.png', opaque=True)
