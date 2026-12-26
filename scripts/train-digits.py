"""
Trains the scanner's digit reader (docs/ar-plan.md, M1 and M3) and writes its weights where the app reads
them: ui/apps/ui-app/src/scan/digits.weights.json.

    python scripts/train-digits.py                   draw, extract, train, measure, write
    python scripts/train-digits.py --reuse           the same pictures as last time, cut again

Three steps, and only the last is Python:

  draw      `make-scan-fixtures.py --train`, on every core: newspaper puzzles photographed badly,
            the entries handwritten with EMNIST, with European hands drawn as strokes, and with fonts
  extract   `ui/apps/ui-app/scripts/extract-cells.ts`, bundled by esbuild and run by node — the
            app's own cell cutter, so the network learns from exactly what the app will show it
  train     a small convolutional network, in numpy, with its forward and backward passes written
            out here: two 3x3 convolutions with a max-pool after each, then two dense layers.
            `digits.ts` is the same forward pass in TypeScript

then the weights are stored as int8 with a scale per output, about a quarter of their float size,
and measured again as stored.

**The acceptance set is never trained on.** It is what the reader is measured against, on photos
of real newspapers that no part of the drawing knows about; a reader that learnt from it would
measure itself. Its PGM copies come from `make-scan-fixtures.py --acceptance`, and this script
makes them when they are missing and the photos are there.

**Fetch EMNIST first**, with `python scripts/fetch-emnist.py`: without it the handwriting is drawn
from fonts alone, which is what the reader was trained on before and read 235 of the acceptance
set's 284 handwritten digits, against 249 with it.

The working files — pictures and extracted cells, a few hundred megabytes — go in `.run/digits/`,
which is git-ignored. Needs numpy and Pillow, and node with the ui workspace installed.
"""
import argparse
import base64
import json
import os
import shutil
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor

import numpy as np

WORK = '.run/digits'
OUT = 'ui/apps/ui-app/src/scan/digits.weights.json'
ACCEPTANCE = 'Resources/scans'
ESBUILD = os.path.join('ui', 'node_modules', '.bin', 'esbuild.cmd' if os.name == 'nt' else 'esbuild')

INPUT = 28
# Empty, printed 1-9, handwritten 1-9 (at HANDWRITTEN + digit), pencil-mark clutter: digits.ts.
CLASSES = 20
HANDWRITTEN = 9
CLUTTER = 19
NAMES = ['empty'] + [str(d) for d in range(1, 10)] + [f'h{d}' for d in range(1, 10)] + ['marks']

C1, C2, D1 = 12, 24, 64


# ---------------------------------------------------------------------------------------------
# Drawing and extracting
# ---------------------------------------------------------------------------------------------

def draw(pictures, workers):
    per = -(-pictures // workers)
    jobs = []
    for k in range(workers):
        out = os.path.join(WORK, f'train{k}')
        shutil.rmtree(out, ignore_errors=True)
        jobs.append(subprocess.Popen([sys.executable, 'scripts/make-scan-fixtures.py', '--train', str(per),
                                      '--out', out, '--seed', str(1000 + k)], stdout=subprocess.DEVNULL))
    for job in jobs:
        if job.wait() != 0:
            sys.exit('Drawing the training pictures failed.')


EXTRACT = os.path.join(WORK, 'extract-cells.mjs')


def bundle():
    subprocess.run([ESBUILD, 'ui/apps/ui-app/scripts/extract-cells.ts', '--bundle', '--platform=node',
                    '--format=esm', f'--outfile={EXTRACT}', '--log-level=warning'], check=True)


def extract(folder, prefix, *flags):
    subprocess.run(['node', EXTRACT, folder, prefix, *flags], check=True, stdout=subprocess.DEVNULL)


def load(prefix):
    with open(prefix + '.json') as f:
        index = json.load(f)
    raw = np.fromfile(prefix + '.bin', dtype=np.uint8).reshape(-1, 1 + INPUT * INPUT)
    x = raw[:, 1:].reshape(-1, 1, INPUT, INPUT).astype(np.float32) / 255
    y = raw[:, 0].astype(np.int64)
    # Which picture each cell came from, so a split never puts one picture on both sides.
    group = np.zeros(len(y), dtype=np.int64)
    blank = []
    for g, picture in enumerate(index['pictures']):
        if picture.get('grid'):
            group[picture['start']:picture['start'] + picture['count']] = g
            blank.extend(picture.get('blank', []))
    return x, y, group, np.array(blank, dtype=np.int64), index


# ---------------------------------------------------------------------------------------------
# The network
# ---------------------------------------------------------------------------------------------

def init(rng):
    def he(*shape, fan):
        return (rng.standard_normal(shape) * np.sqrt(2 / fan)).astype(np.float32)
    return {
        'w1': he(C1, 1, 3, 3, fan=9), 'b1': np.zeros(C1, np.float32),
        'w2': he(C2, C1, 3, 3, fan=C1 * 9), 'b2': np.zeros(C2, np.float32),
        'w3': he(D1, C2 * 7 * 7, fan=C2 * 49), 'b3': np.zeros(D1, np.float32),
        'w4': he(CLASSES, D1, fan=D1), 'b4': np.zeros(CLASSES, np.float32),
    }


def windows(x):
    """Every 3x3 window of `x` (N, C, H, W), zero-padded: (N, H, W, C*9), channel-major like the weights."""
    n, c, h, w = x.shape
    padded = np.pad(x, ((0, 0), (0, 0), (1, 1), (1, 1)))
    view = np.lib.stride_tricks.sliding_window_view(padded, (3, 3), axis=(2, 3))  # N C H W 3 3
    return view.transpose(0, 2, 3, 1, 4, 5).reshape(n, h, w, c * 9)


def conv(x, w, b):
    cols = windows(x)
    y = cols @ w.reshape(w.shape[0], -1).T + b
    return y.transpose(0, 3, 1, 2), cols


def conv_back(dy, cols, w, x_shape):
    n, c, h, wd = x_shape
    dy_ = dy.transpose(0, 2, 3, 1)                               # N H W O
    dw = (cols.reshape(-1, cols.shape[-1]).T @ dy_.reshape(-1, dy_.shape[-1])).T.reshape(w.shape)
    db = dy_.sum(axis=(0, 1, 2))
    dcols = (dy_ @ w.reshape(w.shape[0], -1)).reshape(n, h, wd, c, 3, 3)
    dx = np.zeros((n, c, h + 2, wd + 2), np.float32)
    for kr in range(3):
        for kc in range(3):
            dx[:, :, kr:kr + h, kc:kc + wd] += dcols[:, :, :, :, kr, kc].transpose(0, 3, 1, 2)
    return dx[:, :, 1:-1, 1:-1], dw, db


def pool(x):
    """2x2 max-pooling, and which of each four won — one winner, so a tie passes the gradient back once."""
    n, c, h, w = x.shape
    blocks = x.reshape(n, c, h // 2, 2, w // 2, 2).transpose(0, 1, 2, 4, 3, 5).reshape(n, c, h // 2, w // 2, 4)
    winner = blocks.argmax(axis=4)
    return np.take_along_axis(blocks, winner[..., None], axis=4)[..., 0], winner


def pool_back(dy, winner):
    n, c, h, w = dy.shape
    d = np.zeros((n, c, h, w, 4), np.float32)
    np.put_along_axis(d, winner[..., None], dy[..., None], axis=4)
    return d.reshape(n, c, h, w, 2, 2).transpose(0, 1, 2, 4, 3, 5).reshape(n, c, h * 2, w * 2)


def forward(p, x, keep=False):
    a1, c1 = conv(x, p['w1'], p['b1'])
    r1 = np.maximum(a1, 0)
    p1, m1 = pool(r1)
    a2, c2 = conv(p1, p['w2'], p['b2'])
    r2 = np.maximum(a2, 0)
    p2, m2 = pool(r2)
    f = p2.reshape(len(x), -1)
    a3 = f @ p['w3'].T + p['b3']
    r3 = np.maximum(a3, 0)
    logits = r3 @ p['w4'].T + p['b4']
    if not keep:
        return logits
    return logits, (x, a1, c1, m1, p1, a2, c2, m2, p2, f, a3, r3)


def backward(p, cache, dlogits):
    x, a1, c1, m1, p1, a2, c2, m2, p2, f, a3, r3 = cache
    g = {}
    g['w4'] = dlogits.T @ r3
    g['b4'] = dlogits.sum(0)
    dr3 = dlogits @ p['w4']
    da3 = dr3 * (a3 > 0)
    g['w3'] = da3.T @ f
    g['b3'] = da3.sum(0)
    dp2 = (da3 @ p['w3']).reshape(p2.shape)
    da2 = pool_back(dp2, m2) * (a2 > 0)
    dp1, g['w2'], g['b2'] = conv_back(da2, c2, p['w2'], p1.shape)
    da1 = pool_back(dp1, m1) * (a1 > 0)
    _, g['w1'], g['b1'] = conv_back(da1, c1, p['w1'], x.shape)
    return g


def softmax(z):
    z = z - z.max(axis=1, keepdims=True)
    e = np.exp(z)
    return e / e.sum(axis=1, keepdims=True)


def augment(x, rng):
    """A pixel's shift either way and a little more or less ink: what the cutter does not pin down."""
    out = np.empty_like(x)
    for i in range(len(x)):
        dy, dx = rng.integers(-1, 2, size=2)
        out[i] = np.roll(np.roll(x[i], dy, axis=1), dx, axis=2)
    gain = rng.uniform(0.75, 1.2, size=(len(x), 1, 1, 1)).astype(np.float32)
    return np.clip(out * gain, 0, 1)


def train(x, y, epochs, rng, log):
    p = init(rng)
    m = {k: np.zeros_like(v) for k, v in p.items()}
    v = {k: np.zeros_like(v_) for k, v_ in p.items()}
    step = 0
    batch = 128
    decay = 1e-4
    for epoch in range(epochs):
        lr = 2e-3 * (0.5 ** (epoch // 4))
        order = rng.permutation(len(x))
        loss_sum, right = 0.0, 0
        started = time.time()
        for at in range(0, len(x), batch):
            pick = order[at:at + batch]
            xb = augment(x[pick], rng)
            yb = y[pick]
            logits, cache = forward(p, xb, keep=True)
            prob = softmax(logits)
            loss_sum += -np.log(prob[np.arange(len(yb)), yb] + 1e-9).sum()
            right += (prob.argmax(1) == yb).sum()
            dlogits = prob
            dlogits[np.arange(len(yb)), yb] -= 1
            dlogits /= len(yb)
            g = backward(p, cache, dlogits)
            step += 1
            for k in p:
                grad = g[k] + (decay * p[k] if k.startswith('w') else 0)
                m[k] = 0.9 * m[k] + 0.1 * grad
                v[k] = 0.999 * v[k] + 0.001 * grad * grad
                mh = m[k] / (1 - 0.9 ** step)
                vh = v[k] / (1 - 0.999 ** step)
                p[k] -= (lr * mh / (np.sqrt(vh) + 1e-8)).astype(np.float32)
        log(f'epoch {epoch + 1:2d}: loss {loss_sum / len(x):.4f}, train accuracy {right / len(x):.4f}, '
            f'{time.time() - started:.0f} s')
    return p


def quantise(p):
    """int8 weights with a scale per output, and the float model those make."""
    stored, q = [], {}
    for name, (w, b) in {'conv1': ('w1', 'b1'), 'conv2': ('w2', 'b2'),
                         'dense1': ('w3', 'b3'), 'dense2': ('w4', 'b4')}.items():
        weights = p[w]
        flat = weights.reshape(weights.shape[0], -1)
        scale = np.maximum(np.abs(flat).max(axis=1), 1e-8) / 127
        ints = np.clip(np.round(flat / scale[:, None]), -127, 127).astype(np.int8)
        q[w] = (ints * scale[:, None]).astype(np.float32).reshape(weights.shape)
        q[b] = p[b]
        stored.append({
            'name': name,
            'shape': list(weights.shape),
            'scale': [float(f'{s:.6g}') for s in scale],
            'weights': base64.b64encode(ints.tobytes()).decode('ascii'),
            'bias': [float(f'{v:.6g}') for v in p[b]],
        })
    return stored, q


# ---------------------------------------------------------------------------------------------
# Measuring
# ---------------------------------------------------------------------------------------------

def predict(p, x):
    return np.concatenate([forward(p, x[at:at + 512]).argmax(1) for at in range(0, len(x), 512)]) \
        if len(x) else np.zeros(0, np.int64)


def report(title, truth, guess, log):
    """What matters: every printed digit read as itself and nothing else read as a clue (M1), and
    every handwritten digit read as itself and nothing else read as an entry (M3). Pencil marks and
    an empty cell are the same answer — nothing in the cell — so the one is never counted against
    the other."""
    clue = (truth >= 1) & (truth <= 9)
    said_clue = (guess >= 1) & (guess <= 9)
    entry = (truth > HANDWRITTEN) & (truth < CLUTTER)
    said_entry = (guess > HANDWRITTEN) & (guess < CLUTTER)
    clues_right = (guess[clue] == truth[clue]).sum()
    false_clues = said_clue[~clue].sum()
    entries_right = (guess[entry] == truth[entry]).sum()
    false_entries = said_entry[~entry].sum()
    nothing = (truth == 0) | (truth == CLUTTER)
    said_nothing = (guess == 0) | (guess == CLUTTER)
    log(f'{title}: {len(truth)} cells — printed digits read right {clues_right} of {clue.sum()}'
        f' ({clues_right / max(1, clue.sum()):.2%}), cells read as a clue that are not one {false_clues}'
        f' of {(~clue).sum()}')
    log(f'      handwritten digits read right {entries_right} of {entry.sum()}'
        f' ({entries_right / max(1, entry.sum()):.2%}), cells read as an entry that are not one'
        f' {false_entries} of {(~entry).sum()}, empty or marks read as something {(nothing & ~said_nothing).sum()}'
        f' of {nothing.sum()}')
    confusion = np.zeros((CLASSES, CLASSES), np.int64)
    np.add.at(confusion, (truth, guess), 1)
    log('      ' + ' '.join(f'{n:>5}' for n in NAMES))
    for k in range(CLASSES):
        if confusion[k].sum():
            log(f'{NAMES[k]:>5} ' + ' '.join(f'{c:5d}' for c in confusion[k]))
    return clues_right, clue.sum(), false_clues


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--pictures', type=int, default=1600)
    parser.add_argument('--epochs', type=int, default=16)
    parser.add_argument('--passes', type=int, default=2, help='cuts of each picture, jittered afresh')
    parser.add_argument('--reuse', action='store_true', help="keep the last run's pictures; the cells are cut again")
    parser.add_argument('--seed', type=int, default=7)
    args = parser.parse_args()
    os.makedirs(WORK, exist_ok=True)
    log_file = open(os.path.join(WORK, 'train.log'), 'w')

    def log(line):
        print(line, flush=True)
        log_file.write(line + '\n')
        log_file.flush()

    workers = max(1, (os.cpu_count() or 4) // 2)
    if not args.reuse:
        log(f'drawing {args.pictures} pictures on {workers} workers')
        draw(args.pictures, workers)
    # Always cut again, even reusing the pictures: a change to cells.ts is a change to what the
    # network should learn from. Bundled once, before the extractions run side by side.
    bundle()
    folders = sorted(d for d in os.listdir(WORK) if d.startswith('train') and os.path.isdir(os.path.join(WORK, d)))
    log(f'cutting the cells of {len(folders)} folders')
    with ThreadPoolExecutor(workers) as threads:
        list(threads.map(lambda d: extract(os.path.join(WORK, d), os.path.join(WORK, d + '-cells'),
                                           '--passes', str(args.passes)), folders))
    pgm = os.path.join(ACCEPTANCE, 'pgm')
    if os.path.isdir(ACCEPTANCE) and not os.path.isdir(pgm):
        subprocess.run([sys.executable, 'scripts/make-scan-fixtures.py', '--acceptance'], check=True)
    if os.path.isdir(pgm):
        extract(pgm, os.path.join(WORK, 'acceptance'), '--find')

    parts = [load(os.path.join(WORK, f[:-5])) for f in sorted(os.listdir(WORK))
             if f.startswith('train') and f.endswith('-cells.json')]
    x = np.concatenate([q[0] for q in parts])
    y = np.concatenate([q[1] for q in parts])
    group = np.concatenate([q[2] + 100000 * k for k, q in enumerate(parts)])
    rng = np.random.default_rng(args.seed)

    # A tenth of the pictures held back, whole.
    held = np.isin(group, rng.choice(np.unique(group), size=max(1, len(np.unique(group)) // 10), replace=False))
    log(f'{len(y)} cells with ink; classes {np.bincount(y, minlength=CLASSES).tolist()}; '
        f'{held.sum()} held back')
    p = train(x[~held], y[~held], args.epochs, rng, log)

    stored, q = quantise(p)
    report('drawn, held back, as stored', y[held], predict(q, x[held]), log)

    acceptance = os.path.join(WORK, 'acceptance')
    if os.path.exists(acceptance + '.json'):
        ax, ay, _, blank, _ = load(acceptance)
        truth = np.concatenate([ay, blank])
        guess = np.concatenate([predict(q, ax), np.zeros(len(blank), np.int64)])
        report('acceptance set, cells from where the finder put the grid', truth, guess, log)

    with open(OUT, 'w') as f:
        json.dump({'classes': CLASSES, 'input': INPUT, 'layers': stored}, f, separators=(',', ':'))
        f.write('\n')
    log(f'wrote {OUT}, {os.path.getsize(OUT) // 1024} KB')


if __name__ == '__main__':
    main()
