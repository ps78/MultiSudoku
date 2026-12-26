/**
 * The player's sound effects, made here rather than recorded somewhere else.
 *
 * Every sound is synthesised with the Web Audio API — an oscillator or two and a filtered burst of
 * noise, each shaped by an envelope. No files: nothing to fetch, cache or license, nothing for the
 * service worker to know about, and a sound is a few numbers that can be tuned by ear here rather
 * than a binary regenerated somewhere else.
 *
 * **But a sound is not synthesised as it is played: it is played from a take**, a recording of its
 * voice made in the background as the audio device opens (`record`). Not for speed — building one
 * costs a tenth of a millisecond — but because an envelope drawn on the live clock is pinned to that
 * clock, and Firefox hands a page's changes to its audio thread only once the task that made them is
 * over. A key press is followed in that same task by React redrawing the board, so whatever part of
 * an envelope fell inside the redraw was already in the past when the sound reached the audio thread,
 * and was never heard. Measured in Firefox 157: twenty milliseconds of work after a sound took its
 * first twenty milliseconds off, on every one of forty tries — and a mark's tick lasts
 * twenty-four, so it came and went with how long the board took to draw. Chrome applies a change as
 * it is made and lost nothing, which is how this went unnoticed. A buffer is played from its first
 * sample whenever it starts, in both; measured, it lost nothing in either. Until the takes are in —
 * the first press of a sitting — a sound is made on the spot as before.
 *
 * The time between a press and its sound was elsewhere — in waiting for the press to end, and in
 * opening the audio device on the first one — and {@link installButtonSounds} and `warmUp` are what
 * took it out.
 *
 * Two ways a sound gets played:
 *
 * - **Buttons click by themselves.** {@link installButtonSounds} listens for every press and click
 *   on the document, so a button added to any screen clicks without being told to. A button with
 *   `aria-pressed` is a switch and gets the switch's sound instead, rising as it goes on and falling
 *   as it goes off. `data-sound` on a button overrides both: a sound's name, or `none` for a button
 *   whose sound depends on what pressing it did — a pad key, Erase, Check — and is played by the code
 *   that knows.
 * - **Everything else is asked for by name** with {@link playSound}: a value or a mark going in or
 *   coming out, the verdict of a check, the fireworks.
 *
 * The setting is held here as well as in `preferences.ts`, because the listener and the fireworks
 * play sounds from places no React state reaches. `useSoundEffects` keeps the two in step.
 */

/** Every sound the app makes. */
export type Sound =
  | 'click'
  | 'switchOn'
  | 'switchOff'
  | 'place'
  | 'erase'
  | 'markOn'
  | 'markOff'
  | 'success'
  | 'fail'
  | 'launch'
  | 'burst';

const SOUNDS: readonly Sound[] = [
  'click', 'switchOn', 'switchOff', 'place', 'erase', 'markOn', 'markOff',
  'success', 'fail', 'launch', 'burst',
];

export interface SoundOptions {
  /** Where the sound sits between the speakers, from -1 (left) to 1 (right). */
  pan?: number;
}

/** What playing a sound does. Making it, normally; see {@link setSoundOutput}. */
export type SoundOutput = (sound: Sound, options: SoundOptions) => void;

let enabled = true;
let output: SoundOutput = synthesise;

/** Turns every sound in the app on or off. Called by `useSoundEffects`, and only by it. */
export function setSoundEnabled(on: boolean): void {
  enabled = on;
}

/** Plays a sound, if sound is on. Never throws: a sound is decoration. */
export function playSound(sound: Sound, options: SoundOptions = {}): void {
  if (!enabled) return;

  try {
    output(sound, options);
  } catch {
    /* an audio stack that refuses is a quiet app, not a broken one */
  }
}

/**
 * Replaces what playing a sound does, and returns how to put it back.
 *
 * For the tests, which have no speaker and want to hear *which* sound was played rather than that
 * some oscillators were started. The setting still applies in front of it, so a test can tell an app
 * that was asked to be quiet from one that had nothing to say.
 */
export function setSoundOutput(next: SoundOutput): () => void {
  const previous = output;
  output = next;

  return () => {
    output = previous;
  };
}

/** The enabled button an event landed in — on the glyph inside one is on it — or null. */
function buttonAt(target: EventTarget | null): HTMLButtonElement | null {
  if (!(target instanceof Element)) return null;

  const button = target.closest('button');

  return button && !button.disabled ? button : null;
}

/**
 * Whether an event landed in something that makes its own sounds. Read off the target as the
 * document sees it, which for anything in a shadow root is the element the root is attached to.
 */
function ownSounds(target: EventTarget | null): boolean {
  return target instanceof Element && target.closest('[data-sound="own"]') !== null;
}

/**
 * The sound a click on this element makes, or null for none.
 *
 * Decided from the button the click landed in. Read before React has handled the click, so
 * `aria-pressed` still says what the switch *was*: pressed means it is about to go off.
 */
export function soundForClick(target: EventTarget | null): Sound | null {
  const button = buttonAt(target);
  if (!button) return null;

  const declared = button.dataset.sound;
  if (declared === 'none') return null;
  if (declared && (SOUNDS as readonly string[]).includes(declared)) return declared as Sound;

  const pressed = button.getAttribute('aria-pressed');
  if (pressed === 'true') return 'switchOff';
  if (pressed === 'false') return 'switchOn';

  return 'click';
}

/**
 * Makes every button on the page click, and returns how to stop.
 *
 * One set of listeners on the document rather than a sound in every handler, for the reason the
 * tile is one component: a button that forgot would be the one that felt broken. Capture phase, so
 * they hear an event before anything handling it can stop it going further — and before React
 * changes the `aria-pressed` they read.
 *
 * **Under a mouse or a pen a button sounds as it goes down**, the way a physical one does, and the
 * click that follows is not heard again. A click arrives only when the button comes back up, which
 * for an ordinary press is a tenth of a second later — measured, the largest delay between a
 * press and its sound by a distance, and one that no amount of speed in the audio could buy back.
 * **Under a finger it still sounds on the click**: a touch going down is also how every scroll
 * starts, and a list of tiles that ticked whenever it was scrolled would be worse than a late tick.
 * The keyboard's clicks have no press before them and sound when they arrive.
 *
 * The same presses open the audio device, see {@link warmUp}.
 *
 * **None of it reaches inside `data-sound="own"`**, which is something that makes its own sounds
 * on its own audio device: the cube lab. Its buttons would click twice over, and its first press
 * would open a second device and record every take for sounds nobody there will play.
 */
export function installButtonSounds(root: Document = document): () => void {
  /** The button a press has already sounded for, so the click that ends that press stays quiet. */
  let sounded: HTMLButtonElement | null = null;

  const onPointerDown = (event: PointerEvent) => {
    sounded = null;
    if (event.pointerType === 'touch' || ownSounds(event.target)) return;

    // A mouse going down is a gesture a page may start sound on; a finger going down is not, and
    // waits for it to come up.
    warmUp();

    if (event.button !== 0) return;

    const sound = soundForClick(event.target);
    if (!sound) return;

    sounded = buttonAt(event.target);
    playSound(sound);
  };

  const onPointerUp = (event: PointerEvent) => {
    if (event.pointerType === 'touch' && !ownSounds(event.target)) warmUp();
  };

  const onClick = (event: MouseEvent) => {
    // `detail` is the click count, and zero for a click that no pointer made — the keyboard's, or a
    // script's — which therefore cannot be the end of a press that was already heard
    const heard = sounded !== null && event.detail > 0 && buttonAt(event.target) === sounded;
    sounded = null;
    if (heard || ownSounds(event.target)) return;

    const sound = soundForClick(event.target);
    if (sound) playSound(sound);
  };

  // Not Escape or a shortcut: a browser does not count those as somebody doing something on the page,
  // and a context made on one starts suspended and complains about it in the console.
  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key !== 'Escape' && !event.ctrlKey && !event.metaKey && !event.altKey && !ownSounds(event.target)) warmUp();
  };

  root.addEventListener('pointerdown', onPointerDown, true);
  root.addEventListener('pointerup', onPointerUp, true);
  root.addEventListener('click', onClick, true);
  root.addEventListener('keydown', onKeyDown, true);

  return () => {
    root.removeEventListener('pointerdown', onPointerDown, true);
    root.removeEventListener('pointerup', onPointerUp, true);
    root.removeEventListener('click', onClick, true);
    root.removeEventListener('keydown', onKeyDown, true);
  };
}

/**
 * Gets the audio device going, if sound is on, ahead of anything that wants to be heard.
 *
 * Making a context and having it produce anything are not the same moment: measured in Chrome, the
 * context costs eleven milliseconds to make and its clock first moves forty-five after that — more
 * than a click lasts. Done on demand, every first sound of a sitting paid it, and so did the first
 * one after a phone had suspended the context in the background. So every press and every key asks
 * for the context, at the earliest moment the browser allows a page to start sound — which is often
 * well before the press that wants one: the tap that picks a cell, ahead of the digit typed into it.
 */
function warmUp(): void {
  if (!enabled) return;

  try {
    stage();
  } catch {
    /* as for playSound: decoration */
  }
}

// ---- making them --------------------------------------------------------------------------------

/**
 * What a sound is drawn on: the context, where it goes, and a second or two of white noise that every
 * hiss is cut from. The live context when a sound is made on the spot, an offline one when it is
 * recorded as a take.
 */
interface Stage {
  ctx: BaseAudioContext;
  out: AudioNode;
  noise: AudioBuffer;
}

/** The stage everything is heard on. */
interface LiveStage extends Stage {
  ctx: AudioContext;
}

let shared: LiveStage | null = null;

/**
 * The one audio context, made at the first press or key — or the first sound, if that comes sooner.
 *
 * Not before: a browser lets a page make sound only once somebody has done something on it, and a
 * context made earlier starts suspended and says so in the console. A context the browser suspended
 * anyway — a phone does, in the background; Safari calls it interrupted — is asked to resume on
 * every press and every sound, which costs nothing when it is already running.
 */
function stage(): LiveStage | null {
  if (!shared) {
    const Context =
      window.AudioContext ??
      (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!Context) return null;

    // Asked for the shortest buffer the device will give, which is the browsers' default for a page
    // but said here because this is what it is for: a sound that answers a finger.
    const ctx = new Context({ latencyHint: 'interactive' });

    // A soft limiter last, because the fireworks overlap: three bursts at once would otherwise clip,
    // and clipping is the one sound worse than none. A curve rather than the compressor node, which
    // is not transparent even below its threshold — measured in Chrome, it took nine decibels off a
    // click and added four to a chime, which is the balance between the sounds decided for us.
    // This one is a straight line for anything quiet and only bends where the bursts pile up.
    const limiter = ctx.createWaveShaper();
    limiter.curve = LIMITER_CURVE;
    limiter.oversample = '2x';
    limiter.connect(ctx.destination);

    const volume = ctx.createGain();
    volume.gain.value = 1;
    volume.connect(limiter);

    const noise = ctx.createBuffer(1, Math.round(ctx.sampleRate * NOISE_SECONDS), ctx.sampleRate);
    const samples = noise.getChannelData(0);
    for (let i = 0; i < samples.length; i++) samples[i] = Math.random() * 2 - 1;

    shared = { ctx, out: volume, noise };

    // The takes are recorded from here on, while the press that opened the device is still going.
    // A recording that fails leaves its sound being made on the spot, which is still a sound.
    void record(shared).catch(() => undefined);
  }

  const state: string = shared.ctx.state;
  if (state !== 'running' && state !== 'closed') void shared.ctx.resume().catch(() => undefined);

  return shared;
}

const NOISE_SECONDS = 2;

/**
 * `tanh(2x) / 2` over the shaper's input range: within a quarter of a decibel of a straight line up
 * to 0.15, which is louder than any one everyday sound, and rounding off towards a ceiling of about
 * a half instead of clipping flat at one.
 */
const LIMITER_CURVE = (() => {
  const curve = new Float32Array(1025);
  for (let i = 0; i < curve.length; i++) {
    const x = (i / (curve.length - 1)) * 2 - 1;
    curve[i] = Math.tanh(2 * x) / 2;
  }
  return curve;
})();

/**
 * Where an envelope starts and ends. Not zero: an exponential ramp cannot reach zero, and the audio
 * API throws rather than approximating — a level a hundred decibels down is silence to any ear.
 */
const FLOOR = 0.0001;

/** Plays a sound for real: one of its takes, or — until there is one — the voice made on the spot. */
function synthesise(sound: Sound, options: SoundOptions): void {
  const made = stage();
  if (!made) return;

  let out = made.out;
  // older Safari has no stereo panner; a sound in the middle is still the sound
  if (options.pan !== undefined && typeof made.ctx.createStereoPanner === 'function') {
    const panner = made.ctx.createStereoPanner();
    panner.pan.value = Math.max(-1, Math.min(1, options.pan));
    panner.connect(made.out);
    out = panner;
  }

  const take = pickTake(sound);
  if (take) {
    const source = made.ctx.createBufferSource();
    source.buffer = take;
    source.connect(out);
    // No time given: from its first sample, as soon as the audio thread has it. A time read off the
    // clock is the thing that went wrong.
    source.start();
    return;
  }

  // Now, not a moment ahead: in Chrome that is the next block the audio thread renders. In Firefox it
  // is the start of the sound only if nothing else runs before this task ends, which is why this is
  // the stopgap and the takes are the way a sound is played.
  VOICES[sound]({ ...made, out }, made.ctx.currentTime);
}

// ---- takes --------------------------------------------------------------------------------------

/**
 * How many takes of each sound are kept. One where nothing in the voice is random; a few where the
 * noise is — a hiss is cut from somewhere different in it each time, and the fireworks' crackles fall
 * where they fall — so that two rubs in a row are not the same rub.
 */
const TAKES: Record<Sound, number> = {
  click: 4,
  switchOn: 1,
  switchOff: 1,
  place: 4,
  erase: 4,
  markOn: 4,
  markOff: 4,
  success: 1,
  fail: 1,
  launch: 4,
  burst: 4,
};

/**
 * How long a take is recorded for before its silence is trimmed off: longer than the longest voice,
 * the burst at 1.3 s. The length costs next to nothing — measured, a recording is mostly a fixed two
 * milliseconds, whatever its length.
 */
const TAKE_SECONDS = 1.5;

/** The takes recorded so far, each sound's filling up as they come in. */
const takes: Partial<Record<Sound, AudioBuffer[]>> = {};

/** The take each sound was last played from, so that it is not played twice running. */
const lastTake: Partial<Record<Sound, number>> = {};

/**
 * Records every sound's takes against the live stage — its rate, its noise — one round at a time,
 * so that every sound has its first take before any has its second.
 *
 * In order, not all at once: the everyday sounds lead the list, and are ready within a few
 * milliseconds of the first press. A browser with nothing to record on keeps making them on the
 * spot, and so does a sound whose recording failed.
 */
async function record(live: LiveStage): Promise<void> {
  const Offline =
    window.OfflineAudioContext ??
    (window as unknown as { webkitOfflineAudioContext?: typeof OfflineAudioContext })
      .webkitOfflineAudioContext;
  if (!Offline) return;

  const rounds = Math.max(...SOUNDS.map((sound) => TAKES[sound]));
  for (let round = 0; round < rounds; round++) {
    for (const sound of SOUNDS) {
      if (round >= TAKES[sound]) continue;
      (takes[sound] ??= []).push(await recordTake(Offline, live, sound));
    }
  }
}

/** One take of a sound: its voice played into an offline context, with the silence after it cut off. */
async function recordTake(
  Offline: typeof OfflineAudioContext,
  live: LiveStage,
  sound: Sound,
): Promise<AudioBuffer> {
  const rate = live.ctx.sampleRate;
  const offline = new Offline(1, Math.round(rate * TAKE_SECONDS), rate);
  VOICES[sound]({ ctx: offline, out: offline.destination, noise: live.noise }, 0);

  const recorded = (await offline.startRendering()).getChannelData(0);

  // Every envelope ends at the floor, eighty decibels down, and stays there until its source stops;
  // what is left after the last sample above it is silence.
  let end = recorded.length;
  while (end > 1 && Math.abs(recorded[end - 1] ?? 0) < FLOOR) end--;

  const take = live.ctx.createBuffer(1, end, rate);
  take.getChannelData(0).set(recorded.subarray(0, end));

  return take;
}

/** A take of the sound, never the one it was last played from when there is another — or null. */
function pickTake(sound: Sound): AudioBuffer | null {
  const kept = takes[sound];
  if (!kept || kept.length === 0) return null;

  let index = Math.floor(Math.random() * kept.length);
  if (kept.length > 1 && index === lastTake[sound]) index = (index + 1) % kept.length;
  lastTake[sound] = index;

  return kept[index] ?? null;
}

/** A gain that rises to `peak` and falls away again, connected onwards. What every voice plays into. */
function envelope(s: Stage, at: number, attack: number, decay: number, peak: number): GainNode {
  const gain = s.ctx.createGain();
  gain.gain.setValueAtTime(FLOOR, at);
  gain.gain.exponentialRampToValueAtTime(peak, at + attack);
  gain.gain.exponentialRampToValueAtTime(FLOOR, at + attack + decay);
  gain.connect(s.out);

  return gain;
}

interface ToneSpec {
  type?: OscillatorType;
  /** Pitch at the start, in hertz. */
  from: number;
  /** Pitch it slides to, if it slides. */
  to?: number;
  /** How long the slide takes; the whole decay when not given. */
  glide?: number;
  attack?: number;
  decay: number;
  gain: number;
  /** A low-pass filter's cut-off, to take the edge off a buzzy waveform. */
  lowpass?: number;
}

/** One oscillator, optionally sliding in pitch, inside an envelope. */
function tone(s: Stage, at: number, spec: ToneSpec): void {
  const attack = spec.attack ?? 0.004;
  const oscillator = s.ctx.createOscillator();
  oscillator.type = spec.type ?? 'sine';
  oscillator.frequency.setValueAtTime(spec.from, at);
  if (spec.to !== undefined) {
    oscillator.frequency.exponentialRampToValueAtTime(spec.to, at + (spec.glide ?? attack + spec.decay));
  }

  const amp = envelope(s, at, attack, spec.decay, spec.gain);

  if (spec.lowpass !== undefined) {
    const filter = s.ctx.createBiquadFilter();
    filter.type = 'lowpass';
    filter.frequency.value = spec.lowpass;
    oscillator.connect(filter);
    filter.connect(amp);
  } else {
    oscillator.connect(amp);
  }

  oscillator.start(at);
  oscillator.stop(at + attack + spec.decay + 0.05);
}

interface HissSpec {
  filter: BiquadFilterType;
  /** The filter's frequency at the start. */
  from: number;
  /** Where it sweeps to over the sound, if it sweeps. */
  to?: number;
  q?: number;
  attack?: number;
  decay: number;
  gain: number;
}

/** A burst of noise through one filter, inside an envelope: a tap, a rub, a whoosh or a bang. */
function hiss(s: Stage, at: number, spec: HissSpec): void {
  const attack = spec.attack ?? 0.002;
  const length = attack + spec.decay + 0.05;

  const source = s.ctx.createBufferSource();
  source.buffer = s.noise;

  const filter = s.ctx.createBiquadFilter();
  filter.type = spec.filter;
  filter.Q.value = spec.q ?? 1;
  filter.frequency.setValueAtTime(spec.from, at);
  if (spec.to !== undefined) filter.frequency.exponentialRampToValueAtTime(spec.to, at + attack + spec.decay);

  source.connect(filter);
  filter.connect(envelope(s, at, attack, spec.decay, spec.gain));

  // From somewhere different in the noise each time, so two rubs in a row are not the same rub.
  source.start(at, Math.random() * Math.max(0, NOISE_SECONDS - length));
  source.stop(at + length);
}

/**
 * What each sound is.
 *
 * The everyday ones are quiet and short — they happen on every tap, and a sound that is noticed
 * every time is one somebody turns off. The pairs are told apart by more than pitch: a value going
 * in is a rounded knock and coming out a soft falling one; a mark going in is a pencil's tick and
 * coming out an eraser's rub. A switch is a click's two-note cousin, rising as it goes on and falling
 * as it goes off.
 */
const VOICES: Record<Sound, (s: Stage, at: number) => void> = {
  click: (s, at) => {
    tone(s, at, { from: 1500, to: 950, decay: 0.035, gain: 0.07 });
    hiss(s, at, { filter: 'highpass', from: 3000, decay: 0.012, gain: 0.025 });
  },

  switchOn: (s, at) => {
    tone(s, at, { from: 900, decay: 0.03, gain: 0.065 });
    tone(s, at + 0.05, { from: 1350, decay: 0.045, gain: 0.065 });
  },

  switchOff: (s, at) => {
    tone(s, at, { from: 1350, decay: 0.03, gain: 0.065 });
    tone(s, at + 0.05, { from: 900, decay: 0.045, gain: 0.065 });
  },

  place: (s, at) => {
    tone(s, at, { type: 'triangle', from: 720, to: 460, glide: 0.06, decay: 0.12, gain: 0.11 });
    tone(s, at, { from: 1440, to: 920, glide: 0.04, decay: 0.05, gain: 0.03 });
    hiss(s, at, { filter: 'lowpass', from: 1800, decay: 0.025, gain: 0.04 });
  },

  erase: (s, at) => {
    tone(s, at, { type: 'triangle', from: 540, to: 250, glide: 0.13, attack: 0.008, decay: 0.15, gain: 0.1 });
    hiss(s, at, { filter: 'bandpass', from: 1400, to: 500, attack: 0.01, decay: 0.1, gain: 0.04 });
  },

  // A narrow band of noise keeps only a sliver of its level, which is why these two are given so
  // much more gain than the tones: measured, they peak about where a click does.
  markOn: (s, at) => {
    hiss(s, at, { filter: 'bandpass', from: 5200, q: 2.5, decay: 0.022, gain: 0.22 });
    tone(s, at, { from: 2600, decay: 0.02, gain: 0.035 });
  },

  markOff: (s, at) => {
    hiss(s, at, { filter: 'bandpass', from: 2600, to: 1700, q: 1.5, attack: 0.008, decay: 0.035, gain: 0.16 });
    hiss(s, at + 0.05, { filter: 'bandpass', from: 2200, to: 1400, q: 1.5, attack: 0.008, decay: 0.04, gain: 0.13 });
  },

  // C, E, G and the octave: the most familiar "yes" there is
  success: (s, at) => {
    const notes = [523.25, 659.25, 783.99, 1046.5];
    notes.forEach((pitch, i) => {
      const last = i === notes.length - 1;
      tone(s, at + i * 0.075, { type: 'triangle', from: pitch, decay: last ? 0.5 : 0.22, gain: 0.13 });
      tone(s, at + i * 0.075, { from: pitch * 2, decay: last ? 0.35 : 0.12, gain: 0.03 });
    });
  },

  // two notes falling, with a little buzz under them: unmistakably "not yet", and not a klaxon
  fail: (s, at) => {
    tone(s, at, { type: 'triangle', from: 330, to: 318, decay: 0.16, gain: 0.13 });
    tone(s, at, { type: 'sawtooth', from: 330, to: 318, decay: 0.14, gain: 0.035, lowpass: 1100 });
    tone(s, at + 0.15, { type: 'triangle', from: 247, to: 233, decay: 0.32, gain: 0.13 });
    tone(s, at + 0.15, { type: 'sawtooth', from: 247, to: 233, decay: 0.28, gain: 0.035, lowpass: 900 });
  },

  // the mortar's thump, and the whistle of the shell on its way up
  launch: (s, at) => {
    hiss(s, at, { filter: 'lowpass', from: 600, decay: 0.09, gain: 0.14 });
    tone(s, at + 0.02, { from: 700, to: 1700, glide: 0.55, attack: 0.08, decay: 0.5, gain: 0.02 });
  },

  // the bang, the boom it leaves rolling, and the crackle of the stars burning out
  burst: (s, at) => {
    hiss(s, at, { filter: 'lowpass', from: 1600, to: 140, attack: 0.004, decay: 1.25, gain: 0.2 });
    tone(s, at, { from: 95, to: 42, glide: 0.35, decay: 0.4, gain: 0.16 });

    const crackles = 6 + Math.floor(Math.random() * 12);
    for (let i = 0; i < crackles; i++) {
      hiss(s, at + 0.18 + Math.random() * 0.9, {
        filter: 'highpass',
        from: 3500 + Math.random() * 2500,
        attack: 0.001,
        decay: 0.01 + Math.random() * 0.012,
        gain: 0.03 + Math.random() * 0.06,
      });
    }
  },
};
