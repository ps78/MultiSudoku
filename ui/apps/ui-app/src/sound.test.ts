import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Sound } from './sound';

/**
 * The sound effects: which sound a button makes by itself, that the setting silences all of them,
 * and that every sound can actually be made.
 *
 * The last is the one jsdom cannot show on its own — it has no audio at all, so without a stand-in
 * the code that draws the sounds would never run in a test. The stand-in below records what the
 * real API refuses: an exponential ramp to zero throws in a browser, and since `playSound`
 * swallows whatever a sound throws, a voice that did that would simply be silent with nobody told.
 *
 * Fresh module per test, because the module keeps its audio context and its setting for the life of
 * the page.
 */

let sound: typeof import('./sound');
let heard: Sound[];

/** The document outlives a test, so a listener left on it would go on hearing the next one. */
let installed: (() => void)[] = [];

function install() {
  installed.push(sound.installButtonSounds());
}

beforeEach(async () => {
  vi.resetModules();
  sound = await import('./sound');
  heard = [];
  sound.setSoundOutput((name) => heard.push(name));
});

afterEach(() => {
  for (const remove of installed) remove();
  installed = [];
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
});

function button(attributes: Record<string, string> = {}, text = 'Press'): HTMLButtonElement {
  const element = document.createElement('button');
  element.textContent = text;
  for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
  document.body.append(element);

  return element;
}

describe('which sound a click makes', () => {
  it('is a click for an ordinary button', () => {
    expect(sound.soundForClick(button())).toBe('click');
  });

  it('is a switch going on or off for a button that is a switch', () => {
    // read before the click is handled, so a pressed switch is one about to go off
    expect(sound.soundForClick(button({ 'aria-pressed': 'false' }))).toBe('switchOn');
    expect(sound.soundForClick(button({ 'aria-pressed': 'true' }))).toBe('switchOff');
  });

  it('is whatever the button says, over both', () => {
    expect(sound.soundForClick(button({ 'aria-pressed': 'true', 'data-sound': 'click' }))).toBe('click');
    expect(sound.soundForClick(button({ 'data-sound': 'fail' }))).toBe('fail');
  });

  it('is nothing for a button whose sound is played by the code that knows what it did', () => {
    expect(sound.soundForClick(button({ 'data-sound': 'none' }))).toBeNull();
  });

  it('is an ordinary click for a sound nobody has heard of', () => {
    expect(sound.soundForClick(button({ 'data-sound': 'kazoo' }))).toBe('click');
  });

  it('is the button’s, when the click lands on something inside it', () => {
    const outer = button({ 'aria-pressed': 'false' }, '');
    const glyph = document.createElement('span');
    outer.append(glyph);

    expect(sound.soundForClick(glyph)).toBe('switchOn');
  });

  it('is nothing for a disabled button, or for something that is not a button', () => {
    expect(sound.soundForClick(button({ disabled: '' }))).toBeNull();

    const text = document.createElement('p');
    document.body.append(text);
    expect(sound.soundForClick(text)).toBeNull();
    expect(sound.soundForClick(null)).toBeNull();
  });
});

describe('the buttons on a page', () => {
  it('click by themselves once the listener is in, and stop once it is out', () => {
    install();
    const plain = button();
    const toggle = button({ 'aria-pressed': 'false' });
    const quiet = button({ 'data-sound': 'none' });

    plain.click();
    toggle.click();
    quiet.click();
    expect(heard).toEqual(['click', 'switchOn']);

    installed.pop()?.();
    plain.click();
    expect(heard).toEqual(['click', 'switchOn']);
  });

  it('are heard even when the click goes no further than the button', () => {
    install();
    const plain = button();
    plain.addEventListener('click', (event) => event.stopPropagation());

    plain.click();

    expect(heard).toEqual(['click']);
  });

  it('leave alone whatever makes its own sounds, in a shadow root of its own or not', () => {
    install();
    const own = document.createElement('div');
    own.dataset.sound = 'own';
    const host = document.createElement('div');
    own.append(host);
    document.body.append(own);
    const light = document.createElement('button');
    own.append(light);
    const shadow = document.createElement('button');
    host.attachShadow({ mode: 'open' }).append(shadow);

    for (const inside of [light, shadow]) {
      press(inside, 'mouse', 'down');
      press(inside, 'mouse', 'click');
      press(inside, 'touch', 'click');
    }
    expect(heard).toEqual([]);

    button().click();
    expect(heard).toEqual(['click']);
  });
});

/**
 * A press the way a browser delivers one: the pointer going down, coming up, and — when it came up
 * on the button it went down on — the click, whose `detail` counts the clicks a pointer made.
 */
function press(target: Element, pointerType: 'mouse' | 'pen' | 'touch', step: 'down' | 'up' | 'click') {
  if (step === 'click') {
    target.dispatchEvent(new MouseEvent('click', { bubbles: true, composed: true, detail: 1 }));
  } else {
    target.dispatchEvent(new PointerEvent(`pointer${step}`, { bubbles: true, composed: true, pointerType, button: 0 }));
  }
}

describe('when a button is heard', () => {
  it('is as it goes down under a mouse or a pen, and not again on the click that ends the press', () => {
    install();
    const plain = button();
    const toggle = button({ 'aria-pressed': 'false' });

    press(plain, 'mouse', 'down');
    expect(heard).toEqual(['click']);
    press(plain, 'mouse', 'up');
    press(plain, 'mouse', 'click');
    expect(heard).toEqual(['click']);

    // the switch is read before anything has flipped it, so it is still the sound of going on
    press(toggle, 'pen', 'down');
    press(toggle, 'pen', 'up');
    press(toggle, 'pen', 'click');
    expect(heard).toEqual(['click', 'switchOn']);
  });

  it('is on the click under a finger, because a finger going down may be the start of a scroll', () => {
    install();
    const plain = button();

    press(plain, 'touch', 'down');
    expect(heard).toEqual([]);

    press(plain, 'touch', 'up');
    press(plain, 'touch', 'click');
    expect(heard).toEqual(['click']);
  });

  it('is on the click for one no pointer made, even on the button a press was just heard on', () => {
    install();
    const plain = button();

    // pressed and dragged off, so no click; then the same button from the keyboard
    press(plain, 'mouse', 'down');
    plain.click();

    expect(heard).toEqual(['click', 'click']);
  });

  it('is not held back by a press on something else', () => {
    install();
    const plain = button();
    const text = document.createElement('p');
    document.body.append(text);

    press(text, 'mouse', 'down');
    press(plain, 'mouse', 'click');

    expect(heard).toEqual(['click']);
  });

  it('is never for a press that is not the main button', () => {
    install();
    const plain = button();

    plain.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'mouse', button: 2 }));

    expect(heard).toEqual([]);
  });
});

describe('the setting', () => {
  it('silences every sound while it is off', () => {
    install();

    sound.setSoundEnabled(false);
    sound.playSound('place');
    button().click();
    expect(heard).toEqual([]);

    sound.setSoundEnabled(true);
    sound.playSound('place');
    expect(heard).toEqual(['place']);
  });
});

// ---- making them --------------------------------------------------------------------------------

/** What the stand-in saw the API asked to do that a browser would refuse, or that makes no sense. */
let problems: string[];
let started: number;
let stopped: number;
let contexts: number;
/** What every source was started with, in order: a time and an offset, or nothing at all. */
let starts: number[][];
/** Every buffer source made, to see what was put in it. */
let bufferSources: { buffer: unknown }[];
let recordings: number;

const NOW = 10;

class FakeParam {
  value = 0;

  constructor(
    private readonly name: string,
    private readonly now: number,
  ) {}

  setValueAtTime(value: number, at: number) {
    this.when(at);
    this.value = value;
  }

  linearRampToValueAtTime(value: number, at: number) {
    this.when(at);
    this.value = value;
  }

  exponentialRampToValueAtTime(value: number, at: number) {
    this.when(at);
    // a browser throws a RangeError for this, which playSound would swallow into silence
    if (!(value > 0)) problems.push(`${this.name} ramped exponentially to ${value}`);
    this.value = value;
  }

  private when(at: number) {
    if (!Number.isFinite(at) || at < this.now) problems.push(`${this.name} scheduled at ${at}`);
  }
}

function node<T extends object>(extra: T) {
  return { connect: (target: unknown) => target, disconnect: () => undefined, ...extra };
}

function source(now: number, onStop: (at: number) => void, logged: boolean) {
  let startedAt: number | null = null;

  return {
    start(...args: number[]) {
      if (logged) starts.push(args);
      const [at = now, offset = 0] = args;
      if (at < now || offset < 0) problems.push(`a source started at ${at}, offset ${offset}`);
      startedAt = at;
      started++;
    },
    stop(at: number) {
      if (startedAt === null || at <= startedAt) problems.push(`a source stopped at ${at} before it started`);
      onStop(at);
      stopped++;
    },
  };
}

/** What the live context and an offline one have in common: everything a voice is built from. */
class FakeContext {
  destination = node({});
  /** When the last source a voice started on this context stops. */
  protected lastStop = 0;
  /** Whether its sources' starts go in {@link starts}, which is about what is heard. */
  protected logged = true;

  constructor(
    readonly currentTime: number,
    readonly sampleRate: number,
  ) {}

  private param(name: string) { return new FakeParam(name, this.currentTime); }
  private source() {
    return source(this.currentTime, (at) => { this.lastStop = Math.max(this.lastStop, at); }, this.logged);
  }

  createGain() { return node({ gain: this.param('gain') }); }
  createOscillator() { return node({ type: 'sine', frequency: this.param('frequency'), ...this.source() }); }
  createBufferSource() {
    const made = node({ buffer: null as unknown, ...this.source() });
    bufferSources.push(made);
    return made;
  }
  createBiquadFilter() {
    return node({ type: 'lowpass', frequency: this.param('filter'), Q: this.param('Q') });
  }
  createStereoPanner() { return node({ pan: this.param('pan') }); }
  createWaveShaper() { return node({ curve: null, oversample: 'none' }); }

  createBuffer(_channels: number, length: number, rate: number) {
    const data = new Float32Array(length);
    return { length, duration: length / rate, getChannelData: () => data };
  }
}

class FakeAudioContext extends FakeContext {
  state = 'running';

  constructor() {
    super(NOW, 8000);
    contexts++;
  }

  resume() { return Promise.resolve(); }
}

/** How much of every recording is sound before it falls silent, for a take to be trimmed to. */
const SOUNDING = 100;

class FakeOfflineAudioContext extends FakeContext {
  protected override logged = false;

  constructor(
    _channels: number,
    private readonly length: number,
    rate: number,
  ) {
    super(0, rate);
  }

  startRendering() {
    recordings++;
    const seconds = this.length / this.sampleRate;
    if (this.lastStop > seconds) problems.push(`a ${seconds} s take cut off a sound lasting ${this.lastStop} s`);

    const data = new Float32Array(this.length);
    data.fill(0.5, 0, SOUNDING);

    return Promise.resolve({ getChannelData: () => data });
  }
}

/** Lets the takes being recorded in the background come in. */
const recorded = () => new Promise((resolve) => setTimeout(resolve, 0));

const ALL: Sound[] = [
  'click', 'switchOn', 'switchOff', 'place', 'erase', 'markOn', 'markOff',
  'success', 'fail', 'launch', 'burst',
];

function resetFakes() {
  problems = [];
  started = 0;
  stopped = 0;
  contexts = 0;
  starts = [];
  bufferSources = [];
  recordings = 0;
}

describe('making the sounds', () => {
  beforeEach(async () => {
    resetFakes();
    vi.stubGlobal('AudioContext', FakeAudioContext);

    // the real output this time, not the recorder the other tests listen through
    vi.resetModules();
    sound = await import('./sound');
  });

  it.each(ALL)('makes %s without asking the audio API for anything it would refuse', (name) => {
    sound.playSound(name);

    expect(problems).toEqual([]);
    expect(started).toBeGreaterThan(0);
    // everything started is also stopped, or a node would be left running for the life of the page
    expect(stopped).toBe(started);
  });

  it('places a sound between the speakers when asked to', () => {
    sound.playSound('burst', { pan: -3 });

    expect(problems).toEqual([]);
  });

  it('makes one audio context, and none at all while sound is off', () => {
    sound.setSoundEnabled(false);
    sound.playSound('click');
    expect(contexts).toBe(0);

    sound.setSoundEnabled(true);
    sound.playSound('click');
    sound.playSound('place');
    expect(contexts).toBe(1);
  });

  it('opens the audio device at the first press, before any sound is wanted', () => {
    install();
    const text = document.createElement('p');
    document.body.append(text);

    // a press on nothing that sounds is still the moment a page may start sound, and the device
    // takes longer to open than a click lasts
    press(text, 'mouse', 'down');
    expect(contexts).toBe(1);
    expect(started).toBe(0);
  });

  it('waits for a finger to come up, and for a key that counts as doing something', () => {
    install();
    const text = document.createElement('p');
    document.body.append(text);

    // neither is a gesture a browser lets a page start sound on, and a context made on one would
    // start suspended and say so in the console
    press(text, 'touch', 'down');
    text.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    text.dispatchEvent(new KeyboardEvent('keydown', { key: 'c', ctrlKey: true, bubbles: true }));
    expect(contexts).toBe(0);

    press(text, 'touch', 'up');
    expect(contexts).toBe(1);
  });

  it('opens it on a digit typed, too', () => {
    install();

    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: '5', bubbles: true }));

    expect(contexts).toBe(1);
  });

  it('leaves the device to whatever makes its own sounds on one of its own', () => {
    install();
    const own = document.createElement('div');
    own.dataset.sound = 'own';
    document.body.append(own);
    const inside = document.createElement('p');
    own.attachShadow({ mode: 'open' }).append(inside);

    // the cube lab, whose first press would otherwise open a second device for sounds it never plays
    press(inside, 'mouse', 'down');
    press(inside, 'touch', 'up');
    inside.dispatchEvent(new KeyboardEvent('keydown', { key: '5', bubbles: true, composed: true }));
    expect(contexts).toBe(0);

    press(document.body, 'mouse', 'down');
    expect(contexts).toBe(1);
  });

  it('leaves the device alone while sound is off', () => {
    install();
    sound.setSoundEnabled(false);

    press(document.body, 'mouse', 'down');
    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: '5', bubbles: true }));

    expect(contexts).toBe(0);
  });

  it('is quiet rather than broken where there is no audio at all', async () => {
    vi.stubGlobal('AudioContext', undefined);
    vi.resetModules();
    sound = await import('./sound');

    expect(() => sound.playSound('burst')).not.toThrow();
  });
});

/**
 * A sound played from a take rather than drawn on the live clock: the fix for the pencil mark's tick
 * that Firefox swallowed whenever the board took longer to redraw than the tick lasts.
 */
describe('playing the sounds from takes', () => {
  beforeEach(async () => {
    resetFakes();
    vi.stubGlobal('AudioContext', FakeAudioContext);
    vi.stubGlobal('OfflineAudioContext', FakeOfflineAudioContext);

    vi.resetModules();
    sound = await import('./sound');
  });

  it('records every sound once the device opens, each take long enough to hold all of it', async () => {
    sound.playSound('click');
    await recorded();

    expect(problems).toEqual([]);
    expect(recordings).toBeGreaterThanOrEqual(ALL.length);
  });

  it.each(ALL)('plays %s from a take, started with no time, once there is one', async (name) => {
    sound.playSound(name);
    await recorded();

    const before = starts.length;
    sound.playSound(name);

    // one source, started with no time at all: a time read off the clock is what was lost
    expect(starts.slice(before)).toEqual([[]]);
    expect(problems).toEqual([]);
    // and what it plays is the recording with the silence after it trimmed off
    expect(bufferSources.at(-1)?.buffer).toMatchObject({ length: SOUNDING });
  });

  it('makes a sound on the spot until its take is in', () => {
    sound.playSound('markOn');

    // the voice itself, scheduled on the live clock
    expect(starts.length).toBeGreaterThan(0);
    expect(starts.every((args) => args[0] === NOW)).toBe(true);
  });

  it('does not play the same take twice running', async () => {
    sound.playSound('markOn');
    await recorded();

    const played: unknown[] = [];
    for (let i = 0; i < 20; i++) {
      sound.playSound('markOn');
      played.push(bufferSources.at(-1)?.buffer);
    }

    for (let i = 1; i < played.length; i++) expect(played[i]).not.toBe(played[i - 1]);
  });

  it('goes on making a sound on the spot when it cannot be recorded', async () => {
    vi.stubGlobal(
      'OfflineAudioContext',
      class extends FakeOfflineAudioContext {
        override startRendering(): never {
          throw new Error('no offline rendering here');
        }
      },
    );
    vi.resetModules();
    sound = await import('./sound');

    sound.playSound('markOn');
    await recorded();

    const before = starts.length;
    sound.playSound('markOn');

    expect(starts.length).toBeGreaterThan(before);
    expect(starts.slice(before).every((args) => args[0] === NOW)).toBe(true);
  });
});
