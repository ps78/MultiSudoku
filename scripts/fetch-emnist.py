"""
Fetches EMNIST Digits and keeps it where `make-scan-fixtures.py` writes handwriting from it
(docs/ar-plan.md, M3): `.run/emnist/digits.npz`, the training split's 1 to 9 as 28x28 greyscale,
white strokes on black, upright.

    python scripts/fetch-emnist.py

EMNIST (Cohen, Afshar, Tapson and van Schaik, 2017, arXiv:1702.05373) is NIST Special Database 19
written by thousands of people, which is what the twenty script fonts the drawing had before were
not: real hands. The copy fetched is the Hugging Face dataset `ernestchu/emnist-digits`, as parquet.
Only its training split is kept, and a 0 is dropped — a sudoku has none.

The data is not committed and not needed by the app: it is what the reader is trained from, like the
fonts are. Needs pyarrow, numpy and Pillow. Downloads about 100 MB, once.
"""
import io
import os
import sys
import urllib.request

import numpy as np
from PIL import Image

WORK = '.run/emnist'
URL = ('https://huggingface.co/datasets/ernestchu/emnist-digits/resolve/'
       'refs%2Fconvert%2Fparquet/default/train/0000.parquet')
PARQUET = os.path.join(WORK, 'train.parquet')
OUT = os.path.join(WORK, 'digits.npz')


def main():
    try:
        import pyarrow.parquet as pq
    except ImportError:
        sys.exit('Reading EMNIST needs pyarrow: python -m pip install pyarrow')
    os.makedirs(WORK, exist_ok=True)
    if not os.path.exists(PARQUET):
        print(f'downloading {URL}', flush=True)
        urllib.request.urlretrieve(URL, PARQUET)
    table = pq.read_table(PARQUET)
    labels = np.array(table.column('label').to_pylist(), dtype=np.uint8)
    keep = np.flatnonzero((labels >= 1) & (labels <= 9))
    images = table.column('image').to_pylist()
    digits = np.empty((len(keep), 28, 28), dtype=np.uint8)
    for n, i in enumerate(keep):
        picture = Image.open(io.BytesIO(images[i]['bytes'])).convert('L')
        if picture.size != (28, 28):
            sys.exit(f'Sample {i} is {picture.size}, not 28x28: not the EMNIST this script knows.')
        digits[n] = np.asarray(picture)
    np.savez_compressed(OUT, images=digits, labels=labels[keep])
    print(f'{len(keep)} digits written to {OUT}: ' +
          ', '.join(f'{d}: {(labels[keep] == d).sum()}' for d in range(1, 10)))


if __name__ == '__main__':
    main()
