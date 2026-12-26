/**
 * The lab's sounds, synthesised on the spot with the Web Audio API.
 *
 * The player app's `sound.ts` is the grown-up version: it records each voice as a take, because
 * Firefox only hands a page's audio changes over when the task ends and an envelope drawn on the
 * live clock lost its start under a long redraw. That matters for a click that has to land under a
 * finger. Here the sounds are rewards — a chime when a line fills, a chord when a slice does — and a
 * few milliseconds off the front of one is not worth the machinery, so this is the simple half.
 *
 * Every reward climbs: a placement rises up a pentatonic scale with the combo, so a run of quick
 * correct moves is heard as a run, and a slice is a bigger chord than a line.
 */

export type Cue =
  | 'place'
  | 'strike'
  | 'erase'
  | 'bounce'
  | 'house'
  | 'slice'
  | 'digit'
  | 'unlock'
  | 'hint'
  | 'solved'
  | 'launch'
  | 'burst';

let enabled = true;
let ctx: AudioContext | null = null;
let out: GainNode | null = null;
let noise: AudioBuffer | null = null;

export function setSoundEnabled(on: boolean): void {
  enabled = on;
}

/** Opens the audio device. Called from the first key or press, which is when a page may. */
export function wakeAudio(): void {
  if (!enabled) return;
  try {
    stage();
  } catch {
    /* a page with no audio is a quiet page, not a broken one */
  }
}

function stage(): AudioContext | null {
  if (!ctx) {
    const Context = window.AudioContext ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!Context) return null;
    ctx = new Context({ latencyHint: 'interactive' });

    // tanh, so that the fireworks and a slice's chord landing together round off rather than clip
    const limiter = ctx.createWaveShaper();
    const curve = new Float32Array(1025);
    for (let i = 0; i < curve.length; i++) curve[i] = Math.tanh(2 * ((i / 1024) * 2 - 1)) / 2;
    limiter.curve = curve;
    limiter.connect(ctx.destination);
    out = ctx.createGain();
    out.gain.value = 1;
    out.connect(limiter);

    noise = ctx.createBuffer(1, ctx.sampleRate * 2, ctx.sampleRate);
    const data = noise.getChannelData(0);
    for (let i = 0; i < data.length; i++) data[i] = Math.random() * 2 - 1;
  }
  if (ctx.state === 'suspended') void ctx.resume().catch(() => undefined);
  return ctx;
}

const FLOOR = 0.0001;

function envelope(at: number, attack: number, decay: number, peak: number, pan = 0): GainNode {
  const gain = ctx!.createGain();
  gain.gain.setValueAtTime(FLOOR, at);
  gain.gain.exponentialRampToValueAtTime(peak, at + attack);
  gain.gain.exponentialRampToValueAtTime(FLOOR, at + attack + decay);
  if (pan && typeof ctx!.createStereoPanner === 'function') {
    const panner = ctx!.createStereoPanner();
    panner.pan.value = Math.max(-1, Math.min(1, pan));
    gain.connect(panner);
    panner.connect(out!);
  } else {
    gain.connect(out!);
  }
  return gain;
}

function tone(
  at: number,
  from: number,
  decay: number,
  gain: number,
  { type = 'sine', to, attack = 0.004, pan = 0 }: { type?: OscillatorType; to?: number; attack?: number; pan?: number } = {},
): void {
  const osc = ctx!.createOscillator();
  osc.type = type;
  osc.frequency.setValueAtTime(from, at);
  if (to) osc.frequency.exponentialRampToValueAtTime(to, at + attack + decay);
  osc.connect(envelope(at, attack, decay, gain, pan));
  osc.start(at);
  osc.stop(at + attack + decay + 0.05);
}

function hiss(at: number, filter: BiquadFilterType, from: number, decay: number, gain: number, to?: number, pan = 0): void {
  const source = ctx!.createBufferSource();
  source.buffer = noise;
  const f = ctx!.createBiquadFilter();
  f.type = filter;
  f.frequency.setValueAtTime(from, at);
  if (to) f.frequency.exponentialRampToValueAtTime(to, at + decay);
  source.connect(f);
  f.connect(envelope(at, 0.002, decay, gain, pan));
  source.start(at, Math.random() * 1.5);
  source.stop(at + decay + 0.05);
}

/** C major pentatonic from C5 up, so that any run of notes from it sounds like it belongs together. */
const SCALE = [523.25, 587.33, 659.25, 783.99, 880.0, 1046.5, 1174.66, 1318.51, 1567.98, 1760.0, 2093.0];

function note(step: number): number {
  return SCALE[Math.max(0, Math.min(SCALE.length - 1, step))]!;
}

/**
 * Plays a cue. `step` is how far up the scale: the combo for a placement, the number of houses a
 * move completed for a chime. `pan` places it left to right.
 */
export function play(cue: Cue, { step = 0, pan = 0 }: { step?: number; pan?: number } = {}): void {
  if (!enabled) return;
  try {
    const c = stage();
    if (!c || !out) return;
    const at = c.currentTime + 0.005;
    VOICES[cue](at, step, pan);
  } catch {
    /* decoration */
  }
}

const VOICES: Record<Cue, (at: number, step: number, pan: number) => void> = {
  place: (at, step, pan) => {
    const f = note(step);
    tone(at, f, 0.16, 0.1, { type: 'triangle', pan });
    tone(at, f * 2, 0.07, 0.025, { pan });
    hiss(at, 'lowpass', 2200, 0.02, 0.035, undefined, pan);
  },

  strike: (at, _step, pan) => {
    hiss(at, 'bandpass', 4800, 0.024, 0.2, 2600, pan);
  },

  erase: (at, _s, pan) => {
    tone(at, 520, 0.14, 0.08, { type: 'triangle', to: 260, attack: 0.006, pan });
  },

  bounce: (at, _s, pan) => {
    tone(at, 180, 0.18, 0.14, { type: 'triangle', to: 120, pan });
    tone(at, 185, 0.16, 0.035, { type: 'sawtooth', to: 118, pan });
    hiss(at, 'lowpass', 500, 0.08, 0.08, undefined, pan);
  },

  // two notes a fifth apart, higher for every extra house the move finished at once
  house: (at, step, pan) => {
    const f = note(4 + step);
    tone(at, f, 0.32, 0.075, { type: 'triangle', pan });
    tone(at + 0.07, f * 1.5, 0.42, 0.06, { type: 'triangle', pan });
    tone(at + 0.07, f * 3, 0.25, 0.012, { pan });
  },

  // a rising arpeggio and a held chord under it, with a shimmer on top
  slice: (at) => {
    const chord = [392.0, 523.25, 659.25, 783.99, 1046.5];
    chord.forEach((f, i) => {
      tone(at + i * 0.055, f, 0.9 - i * 0.08, 0.075, { type: 'triangle', pan: (i - 2) * 0.25 });
      tone(at + i * 0.055, f * 2, 0.4, 0.015, { pan: (i - 2) * 0.25 });
    });
    for (let i = 0; i < 8; i++) tone(at + 0.3 + i * 0.045, note(6 + (i % 5)), 0.12, 0.018, { pan: Math.sin(i) * 0.6 });
  },

  digit: (at) => {
    [783.99, 987.77, 1174.66, 1567.98].forEach((f, i) => {
      tone(at + i * 0.09, f, i === 3 ? 0.6 : 0.18, 0.08, { type: 'square', attack: 0.006 });
    });
  },

  // something opened up elsewhere: a soft glassy ping
  unlock: (at, step, pan) => {
    tone(at, note(7 + (step % 3)), 0.25, 0.03, { pan });
    tone(at, note(7 + (step % 3)) * 2.01, 0.18, 0.01, { pan });
  },

  hint: (at) => {
    tone(at, 880, 0.12, 0.05, { attack: 0.01 });
    tone(at + 0.09, 1174.66, 0.2, 0.05, { attack: 0.01 });
  },

  solved: (at) => {
    const chord = [261.63, 329.63, 392.0, 523.25, 659.25, 783.99, 1046.5];
    chord.forEach((f, i) => tone(at + i * 0.08, f, 1.8, 0.07, { type: 'triangle', pan: (i - 3) * 0.2 }));
  },

  launch: (at, _s, pan) => {
    hiss(at, 'lowpass', 600, 0.09, 0.12, undefined, pan);
    tone(at + 0.02, 700, 0.5, 0.018, { to: 1700, attack: 0.08, pan });
  },

  burst: (at, _s, pan) => {
    hiss(at, 'lowpass', 1600, 1.2, 0.18, 140, pan);
    tone(at, 95, 0.4, 0.14, { to: 42, pan });
    for (let i = 0; i < 10; i++) hiss(at + 0.18 + Math.random() * 0.8, 'highpass', 4000, 0.015, 0.05, undefined, pan);
  },
};
