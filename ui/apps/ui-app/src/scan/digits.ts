import { INPUT } from './cells';

/**
 * Step 4 of the scan pipeline: what is written in a cell, from the picture `cells.ts` made of it.
 *
 * A small convolutional network, run by the forward pass below — two 3×3 convolutions with a
 * max-pool after each, then two dense layers — whose weights are trained by
 * `scripts/train-digits.py` and committed as `digits.weights.json`. No library: the whole of it is
 * a few loops, and the plan's sixth principle is that a page of code beats a dependency.
 *
 * Twenty classes (M3): an empty cell, a **printed** 1 to 9, a **handwritten** 1 to 9, and pencil-mark
 * clutter. The split between printed and handwritten is what tells clues from entries — the whole of
 * the difference between a puzzle, a solve in progress and a solved board — and clutter is a class
 * of its own so that the small digits in a cell's corners read as nothing rather than as a value: a
 * reader that took a corner 3 for an entry would turn every honest solve into a wrong one.
 */

/** Class 0: nothing written in the cell. */
export const EMPTY = 0;
/** Classes 10 to 18: a handwritten 1 to 9, at `HANDWRITTEN + digit`. */
export const HANDWRITTEN = 9;
/** Class 19: pencil marks, a smudge — written, but neither a clue nor an entry. */
export const CLUTTER = 19;
export const CLASSES = 20;

/** The printed digit a class stands for, or 0. */
export function printedDigit(klass: number): number {
  return klass >= 1 && klass <= 9 ? klass : 0;
}

/** The handwritten digit a class stands for, or 0. */
export function handwrittenDigit(klass: number): number {
  return klass > HANDWRITTEN && klass < CLUTTER ? klass - HANDWRITTEN : 0;
}

/** Each class's name, for the debug view and the training report. */
export const CLASS_NAMES: readonly string[] = [
  'empty',
  ...[1, 2, 3, 4, 5, 6, 7, 8, 9].map(String),
  ...[1, 2, 3, 4, 5, 6, 7, 8, 9].map((d) => `h${d}`),
  'marks',
];

/** A layer as the training script writes it: int8 weights with a scale per output, and float biases. */
interface StoredLayer {
  name: string;
  /** [out, in, kh, kw] for a convolution, [out, in] for a dense layer. */
  shape: number[];
  scale: number[];
  /** Base64 of the int8 weights, row-major in `shape`. */
  weights: string;
  bias: number[];
}

export interface StoredModel {
  classes: number;
  input: number;
  layers: StoredLayer[];
}

interface Layer {
  shape: number[];
  weights: Float32Array;
  bias: Float32Array;
}

export interface DigitModel {
  /** The probability of each class for one cell's input, `INPUT`² values, row by row. */
  classify(input: Float32Array): Float32Array;
}

export function loadModel(stored: StoredModel): DigitModel {
  if (stored.input !== INPUT || stored.classes !== CLASSES) {
    throw new Error(`The digit model reads ${stored.input}-pixel cells into ${stored.classes} classes, not ${INPUT} into ${CLASSES}.`);
  }
  const layers = stored.layers.map(decode);
  const [conv1, conv2, dense1, dense2] = layers;
  if (!conv1 || !conv2 || !dense1 || !dense2) throw new Error('The digit model is missing a layer.');

  return {
    classify(input) {
      let x = convolve(input, 1, INPUT, conv1);
      x = pool(x, conv1.shape[0]!, INPUT);
      x = convolve(x, conv1.shape[0]!, INPUT / 2, conv2);
      x = pool(x, conv2.shape[0]!, INPUT / 2);
      x = dense(x, dense1, true);
      return softmax(dense(x, dense2, false));
    },
  };
}

function decode(layer: StoredLayer): Layer {
  const bytes = Uint8Array.from(atob(layer.weights), (c) => c.charCodeAt(0));
  const quantised = new Int8Array(bytes.buffer, bytes.byteOffset, bytes.length);
  const out = layer.shape[0]!;
  const per = quantised.length / out;
  const weights = new Float32Array(quantised.length);
  for (let o = 0; o < out; o++) {
    const scale = layer.scale[o]!;
    for (let k = 0; k < per; k++) weights[o * per + k] = quantised[o * per + k]! * scale;
  }
  return { shape: layer.shape, weights, bias: Float32Array.from(layer.bias) };
}

/** A 3×3 convolution, padded to keep the size, then ReLU. Channels first: [channel][y][x]. */
function convolve(x: Float32Array, channels: number, size: number, layer: Layer): Float32Array {
  const out = layer.shape[0]!;
  const area = size * size;
  const { weights, bias } = layer;

  // The input with a border of zeros, so that no tap needs asking whether it fell off the edge.
  const wide = size + 2;
  const padded = new Float32Array(channels * wide * wide);
  for (let i = 0; i < channels; i++) {
    for (let r = 0; r < size; r++) {
      padded.set(x.subarray(i * area + r * size, i * area + r * size + size), i * wide * wide + (r + 1) * wide + 1);
    }
  }

  // One tap at a time over a whole plane: the inner loop is a plain multiply-add along a row, which
  // is what makes this a few times quicker than summing the nine taps pixel by pixel.
  const y = new Float32Array(out * area);
  for (let o = 0; o < out; o++) {
    const plane = o * area;
    y.fill(bias[o]!, plane, plane + area);
    for (let i = 0; i < channels; i++) {
      const src = i * wide * wide;
      for (let tap = 0; tap < 9; tap++) {
        const w = weights[(o * channels + i) * 9 + tap]!;
        if (w === 0) continue;
        const from = src + Math.floor(tap / 3) * wide + (tap % 3);
        for (let r = 0; r < size; r++) {
          const row = from + r * wide;
          const to = plane + r * size;
          for (let c = 0; c < size; c++) y[to + c]! += w * padded[row + c]!;
        }
      }
    }
  }
  for (let k = 0; k < y.length; k++) if (y[k]! < 0) y[k] = 0;
  return y;
}

/** 2×2 max-pooling, halving each side. */
function pool(x: Float32Array, channels: number, size: number): Float32Array {
  const half = size / 2;
  const y = new Float32Array(channels * half * half);
  for (let ch = 0; ch < channels; ch++) {
    const src = ch * size * size;
    for (let r = 0; r < half; r++) {
      for (let c = 0; c < half; c++) {
        const i = src + 2 * r * size + 2 * c;
        y[ch * half * half + r * half + c] = Math.max(x[i]!, x[i + 1]!, x[i + size]!, x[i + size + 1]!);
      }
    }
  }
  return y;
}

function dense(x: Float32Array, layer: Layer, relu: boolean): Float32Array {
  const [out, inputs] = layer.shape as [number, number];
  const y = new Float32Array(out);
  for (let o = 0; o < out; o++) {
    let sum = layer.bias[o]!;
    const row = o * inputs;
    for (let i = 0; i < inputs; i++) sum += layer.weights[row + i]! * x[i]!;
    y[o] = relu && sum < 0 ? 0 : sum;
  }
  return y;
}

function softmax(x: Float32Array): Float32Array {
  const top = Math.max(...x);
  let sum = 0;
  for (let i = 0; i < x.length; i++) {
    x[i] = Math.exp(x[i]! - top);
    sum += x[i]!;
  }
  for (let i = 0; i < x.length; i++) x[i]! /= sum;
  return x;
}
