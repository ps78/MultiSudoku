"""
Re-encodes the player app's background images from the originals in `Resources/images`.

    python scripts/make-backgrounds.py

The originals are ~2 MB PNGs each, and seven of them is fourteen megabytes in the built app, in the
Docker image, and over the wire on a phone. They are also never read for detail: the layer sits
behind a scrim at whatever opacity the theme asks for, drawn with `background-size: cover`, with
frosted cards on top of it. So they are resampled to a phone-sized long edge and stored as WebP,
which is about a thirtieth of the size and indistinguishable through the scrim.

Committed rather than built on deploy, because the Dockerfile's node stage runs `vite build` and
has no Python in it — and because a handful of images that change once a year are not worth a
build step.
Keep the originals in `Resources/images`: they are the source, and re-encoding a re-encode loses a
little more each time.

The names here are what `background.ts` offers in Settings. Renaming one renames the file, so the
preference stored in a browser stops matching and falls back to the default — which is why they are
named for what the picture looks like rather than numbered.
"""
import os
from PIL import Image

SOURCE = 'Resources/images'
OUT = 'ui/apps/ui-app/public/backgrounds'

# Source file number -> the name the app knows it by.
NAMES = {
    1: 'pastel', 2: 'violet', 3: 'rose', 4: 'midnight', 5: 'neon', 6: 'magenta', 7: 'crimson',
}

# Long edge, in CSS pixels times two. A phone is 400 points wide at most in this app, and the page
# is capped at 560; 1440 covers the tallest of those at 2x with room to spare.
LONG_EDGE = 1440

# High enough that no banding shows through the scrim, low enough to stay under a quarter megabyte.
QUALITY = 72


def main():
    os.makedirs(OUT, exist_ok=True)

    for number, name in NAMES.items():
        source = os.path.join(SOURCE, f'background_app_player_{number}.png')
        image = Image.open(source).convert('RGB')

        scale = LONG_EDGE / max(image.size)
        if scale < 1:
            image = image.resize(
                (round(image.width * scale), round(image.height * scale)), Image.LANCZOS)

        # method=6 is the slowest and smallest setting. Seven images once in a while: take it.
        target = os.path.join(OUT, f'{name}.webp')
        image.save(target, 'WEBP', quality=QUALITY, method=6)

        print(f'{target}  {image.width}x{image.height}  {os.path.getsize(target) // 1024} KB')


if __name__ == '__main__':
    main()
