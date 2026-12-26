import { memo, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { ThemeToggle, formatDuration } from '@multisudoku/shared';
import { cellAt, coordsOf, geometryOf, type Geometry } from '../model/geometry';
import * as G from '../model/game';
import { bit, count } from '../model/digits';
import { subcubeDigit, type Move } from '../model/moves';
import { candidatesOf } from '../model/solver';
import { waveBeat } from '../model/autofill';
import { summarise } from '../model/playtest';
import { tierOfPlacement } from '../view/derive';
import { PlaytestPanel, cellName, describe, subcubeName } from '../view/Side';
import { Fireworks } from '../view/Fireworks';
import { play, setSoundEnabled, wakeAudio } from '../sound';
import { ClockText, useClock } from '../clock';
import { demoFromUrl } from '../demo';
import { loadGame, loadSpaceSettings, saveGame, saveSpaceSettings, type SpaceSettings } from '../storage';
import type { WorkerReply, WorkerRequest } from '../generate.worker';
import { analyseStall, digitOf, keyMovesOf, pickHint, singlesWave, subcubeOf, targetOf } from './analysis';
import { newAnim, pulse, reset as resetAnim, track } from './anim';
import type { SceneState, SpaceHelp } from './scene';
import { ViewStore } from './store';
import { useStall } from './useStall';
import { View3D, type CellAction } from './View3D';
import { useFrame } from '../frame';

/**
 * The Space view: the key-move cube played in three dimensions.
 *
 * The planes view (`App.tsx`) lays the cube out flat, three slices at a time, and keeps the 3D
 * cube in a corner. This one turns that round: the whole cube fills the page in 3D, the selected
 * sub-cube sits beside it close up, and both show **one digit at a time, in its colour alone** —
 * where its copies are and where it can still go. Numbers are never drawn in 3D; the pad of nine
 * colours is how a digit is chosen.
 *
 * **Every single fills itself** — full houses, cross-hatching, hidden and naked singles — in waves,
 * as the planes view does for a key-move cube. What is left for the player is the moves that set the
 * waves going again, and here those are always about one digit: the sub-cube rule above all, and the
 * engine's interactions, a box's places for a digit against a line through it. Both are patterns
 * of one colour in space, which is what this view is for seeing.
 *
 * - **The cube** is for finding: point at a cell to see its three lines and the candidates it would
 *   take, click to bring its sub-cube up close, double-click to play the digit there. With a
 *   sub-cube up close the cube is narrowed to it — only the cells its 27 can see are left, and the
 *   rest is wire boxes — and a click on nothing, Escape, or *Whole cube* opens it up again.
 * - **The sub-cube** is for doing: a click on a candidate places the digit, or strikes it in Strike
 *   mode; a right click or Shift strikes whatever the mode.
 *
 * **Fast is the requirement.** The canvases draw on their own clock with WebGL and never wait for
 * React; what the pointer does never reaches React's state; and the dear part of a stall — every
 * move played forward to see what it sets off — runs in a worker (`useStall`). On the page's thread
 * a change costs the candidates and one sweep for singles, well under a millisecond.
 */

const SLOT = 'space';

interface Toast {
  id: number;
  text: string;
  tone: 'good' | 'bad' | 'info' | 'gold';
}

const HELP: { id: SpaceHelp; name: string; blurb: string }[] = [
  { id: 'off', name: 'Off', blurb: 'nothing lit: find every key move yourself' },
  { id: 'subcubes', name: 'Where', blurb: 'box the sub-cubes a key move for the digit is in, and dot the digits that have one' },
  { id: 'cells', name: 'What', blurb: 'and mark the cell a key move fills (gold ring) or strikes from (red cross)' },
];

const DIGITS = [1, 2, 3, 4, 5, 6, 7, 8, 9] as const;

function centre(geo: Geometry): number {
  return cellAt(geo, [4, 4, 4]);
}

export function Space() {
  const geo = geometryOf('cube');
  const { theme, links } = useFrame();
  const [settings, setSettings] = useState<SpaceSettings>(loadSpaceSettings);
  const [demo] = useState(() => {
    const d = demoFromUrl();
    return d && d.kind === 'cube' ? d : null;
  });
  const [initial] = useState(() => (demo ? null : loadGame(SLOT, geo.cellCount)));
  const [game, setGame] = useState<G.Game | null>(initial?.game ?? null);
  // -1 is no selection: the whole cube on show, and nothing close up
  const [selected, setSelected] = useState(-1);
  const [striking, setStriking] = useState(false);
  const [hint, setHint] = useState<Move | null>(null);
  const [toasts, setToasts] = useState<Toast[]>([]);
  const [making, setMaking] = useState<number | null>(null);
  const [makeError, setMakeError] = useState<string | null>(null);
  const [celebrating, setCelebrating] = useState(false);
  const [store] = useState(() => new ViewStore());
  const [anim] = useState(() => newAnim(geo));
  const digit = settings.digit;

  const solved = game ? G.isSolved(game) : false;
  const clock = useClock(!!game && !solved && making === null);
  useEffect(() => {
    if (initial) clock.reset(initial.elapsedMs);
  }, [initial, clock]);

  useEffect(() => {
    setSoundEnabled(settings.sound);
    store.spin = settings.spin;
    store.touch();
    saveSpaceSettings(settings);
  }, [settings, store]);

  // ---- keeping it ---------------------------------------------------------------------------------

  // A moment after every change, on the way out, and on leaving for the planes view. A demo saves nothing.
  useEffect(() => {
    if (demo) return;
    const timer = window.setTimeout(() => saveGame(SLOT, game, clock.read()), 600);
    return () => window.clearTimeout(timer);
  }, [game, demo, clock]);
  const saveNow = useRef<() => void>(() => undefined);
  saveNow.current = () => {
    if (!demo) saveGame(SLOT, game, clock.read());
  };
  useEffect(() => {
    const away = () => saveNow.current();
    window.addEventListener('pagehide', away);
    return () => {
      window.removeEventListener('pagehide', away);
      away();
    };
  }, []);

  // ---- what follows from the board -------------------------------------------------------------------

  const board = game?.board;
  const values = board?.values;
  const cand = useMemo(() => (board ? candidatesOf(geo, board.values, board.struck) : null), [geo, board]);
  const wave = useMemo(() => (values && cand ? singlesWave(geo, values, cand) : []), [geo, values, cand]);
  const stalled = !!game && !solved && wave.length === 0;
  const stall = useStall(geo, board, stalled);
  const keys = useMemo(() => (stall ? keyMovesOf(stall.options) : null), [stall]);

  // the moments the 3D views draw: what went in, what went out
  useLayoutEffect(() => {
    if (values && cand) track(anim, geo, values, cand, performance.now());
  }, [anim, geo, values, cand]);

  const byDigit = useMemo(() => {
    const out: Move[][] = DIGITS.map(() => []);
    for (const m of keys?.moves ?? []) out[digitOf(m) - 1]?.push(m);
    return out;
  }, [keys]);

  const placedOf = useMemo(() => {
    const n = new Array<number>(10).fill(0);
    if (values) for (const v of values) n[v]!++;
    return n;
  }, [values]);

  // a hint is about the board it was asked of
  useEffect(() => setHint(null), [board]);

  // ---- feedback -----------------------------------------------------------------------------------

  const nextToast = useRef(1);
  const toast = useCallback((text: string, tone: Toast['tone'] = 'info') => {
    const id = nextToast.current++;
    setToasts((list) => [...list.slice(-3), { id, text, tone }]);
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 2600);
  }, []);

  const panOf = useCallback((cell: number) => (coordsOf(geo, cell)[0] / 8 - 0.5) * 1.2, [geo]);

  /** What a set of digits going in finished, heard and named: lines and boxes, slices, a digit, the cube. */
  const announce = useCallback(
    (after: Uint8Array, solution: Uint8Array, cells: readonly number[]) => {
      const houses = new Set<number>();
      const slices = new Set<number>();
      const digits = new Set<number>();
      for (const cell of cells) {
        const done = G.completedBy(geo, after, solution, cell);
        for (const h of done.houses) houses.add(h);
        for (const s of done.slices) slices.add(s);
        if (done.digit) digits.add(done.digit);
      }
      const pan = panOf(cells[0] ?? 0);
      if (houses.size > 0) window.setTimeout(() => play('house', { step: Math.min(houses.size - 1, 6), pan }), 140);
      if (slices.size > 0) {
        const finished = geo.slices.filter((sl) => sl.cells.every((c) => after[c])).length;
        const names = [...slices].map((s) => `${'xyz'[geo.slices[s]!.axis]} ${geo.slices[s]!.at + 1}`);
        toast(`${names.length === 1 ? 'Slice' : 'Slices'} ${names.join(', ')} complete: ${finished} of 27`, 'gold');
        window.setTimeout(() => play('slice'), 300);
      }
      for (const d of digits) {
        window.setTimeout(() => {
          play('digit');
          toast(`Every ${d} is in`, 'gold');
        }, 450);
      }
      if (after.every((v, i) => v === solution[i])) {
        // the finale is the whole cube thrown apart, so nothing stays up close
        setSelected(-1);
        window.setTimeout(() => {
          anim.burstAt = performance.now();
          anim.version++;
          play('solved');
        }, 650);
        window.setTimeout(() => setCelebrating(true), 900);
      }
    },
    [geo, anim, panOf, toast],
  );

  // ---- the game -------------------------------------------------------------------------------------

  // The game as it stands right now, ahead of the next render: a wave writes into it a beat at a
  // time while the player may be making the next move, so every action reads and commits here.
  const gameRef = useRef(game);
  gameRef.current = game;
  const commit = useCallback((next: G.Game) => {
    gameRef.current = next;
    setGame(next);
  }, []);
  const latest = useRef({ cand, digit, keys, striking, selected });
  latest.current = { cand, digit, keys, striking, selected };

  /**
   * The singles, filling themselves: whenever the board holds one, the next wave goes in a beat
   * later, all at once, and the board that leaves is looked at again. Watching the board rather than
   * the moves is what makes the opening cascade, a move made mid-cascade and an undo all come right.
   */
  const cascade = useRef({ waves: 0, cells: 0 });
  useEffect(() => {
    if (!game || solved) return;
    if (wave.length === 0) {
      const { waves, cells } = cascade.current;
      if (waves > 0 && cells >= 2) toast(`Cascade: ${cells} cells`, 'gold');
      cascade.current = { waves: 0, cells: 0 };
      return;
    }
    const at = game.board;
    const n = cascade.current.waves;
    const timer = window.setTimeout(() => {
      const current = gameRef.current;
      if (!current || current.board !== at) return;
      const next = G.autoPlaceAll(current, wave, clock.read(), geo);
      if (next === current) return;
      cascade.current = { waves: n + 1, cells: cascade.current.cells + wave.length };
      commit(next);
      play('place', { step: Math.min(n, 10), pan: panOf(wave[0]!.cell) });
      announce(next.board.values, next.solution, wave.map((w) => w.cell));
    }, waveBeat(n));
    return () => window.clearTimeout(timer);
  }, [game, wave, solved, geo, clock, commit, panOf, announce, toast]);

  /** Places the digit on show in a cell, or strikes it there. Only where it is a candidate. */
  const act = useCallback(
    (cell: number, strike: boolean, digitToPlay?: number) => {
      const current = gameRef.current;
      const { cand: c, digit: shown, keys: k } = latest.current;
      const d = digitToPlay ?? shown;
      if (cell < 0 || !current || !c || G.isSolved(current) || current.board.values[cell] || !(c[cell]! & bit(d))) return;
      wakeAudio();
      const pan = panOf(cell);
      const now = performance.now();
      if (strike) {
        const { game: next, outcome } = G.toggleStrike(current, cell, d, 'bounce', clock.read());
        if (outcome === 'nothing') return;
        commit(next);
        if (outcome === 'bounced') {
          pulse(anim, cell, 'bad', now);
          play('bounce', { pan });
          toast(`${d} is the answer there`, 'bad');
        } else play('strike', { pan });
        return;
      }
      const tier = k ? tierOfPlacement(k.moves, cell, d) : null;
      const { game: next, outcome } = G.place(current, cell, d, 'bounce', { t: clock.read(), tier, ready: 0 });
      if (outcome === 'nothing') return;
      commit(next);
      if (outcome === 'bounced') {
        pulse(anim, cell, 'bad', now);
        play('bounce', { pan });
        toast(`${d} does not go there`, 'bad');
        return;
      }
      play('place', { pan });
      announce(next.board.values, next.solution, [cell]);
    },
    [anim, clock, commit, panOf, toast, announce],
  );

  const onCell = useCallback(
    (view: 'cube' | 'subcube', cell: number, action: CellAction) => {
      // a click on nothing opens the cube up again; in the close-up it is only a miss
      if (action === 'empty') {
        if (view === 'cube') setSelected(-1);
        return;
      }
      const { cand: c, digit: d, striking: s } = latest.current;
      const open = !!c && !gameRef.current?.board.values[cell] && (c[cell]! & bit(d)) !== 0;
      setSelected(cell);
      if (action === 'box') return;
      if (action === 'strike') return act(cell, true);
      if (view === 'cube') {
        if (action === 'double') act(cell, s);
        return;
      }
      if (action === 'click' && open) act(cell, s);
    },
    [act],
  );
  const onCubeCell = useCallback((cell: number, action: CellAction) => onCell('cube', cell, action), [onCell]);
  const onSubCell = useCallback((cell: number, action: CellAction) => onCell('subcube', cell, action), [onCell]);

  const undoMove = useCallback(() => {
    const current = gameRef.current;
    if (!current || current.history.length === 0) return;
    commit(G.undo(current, clock.read()));
    play('erase');
  }, [clock, commit]);

  const chooseDigit = useCallback((d: number) => setSettings((s) => (s.digit === d ? s : { ...s, digit: d })), []);

  const askHint = useCallback(() => {
    const current = gameRef.current;
    if (!current || G.isSolved(current)) return;
    if (wave.length > 0) return toast('The singles are still filling in', 'info');
    const options = stall?.options ?? analyseStall(geo, current.board.values, current.board.struck);
    const from = latest.current.selected >= 0 ? latest.current.selected : centre(geo);
    const move = pickHint(geo, options, latest.current.digit, from);
    if (!move) return toast('No move about one digit is on offer here. Undo, or strike on a hunch.', 'info');
    commit(G.noteHint(current, clock.read()));
    setHint(move);
    chooseDigit(digitOf(move));
    setSelected(targetOf(move));
    play('hint');
  }, [geo, wave, stall, clock, commit, toast, chooseDigit]);

  const applyHint = useCallback(() => {
    const current = gameRef.current;
    if (!hint || !current) return;
    if (hint.place) act(hint.place.cell, false, hint.place.digit);
    else {
      commit(G.strikeAll(current, hint.eliminate, clock.read()));
      play('strike');
    }
  }, [hint, act, clock, commit]);

  /** To the next sub-cube with a key move for the digit — or, with none, to the next digit that has one. */
  const lastJump = useRef(-1);
  const nextMove = useCallback(() => {
    if (!keys) return toast(wave.length > 0 ? 'The singles are still filling in' : 'Still looking…', 'info');
    const d = latest.current.digit;
    let pool = byDigit[d - 1]!;
    let to = d;
    for (let i = 1; pool.length === 0 && i < 9; i++) {
      to = ((d - 1 + i) % 9) + 1;
      pool = byDigit[to - 1]!;
    }
    if (pool.length === 0) return toast('No key move about one digit here', 'info');
    if (to !== d) chooseDigit(to);
    const ordered = [...pool].sort((a, b) => subcubeOf(geo, a) - subcubeOf(geo, b));
    const pick = ordered.find((m) => subcubeOf(geo, m) > lastJump.current) ?? ordered[0]!;
    lastJump.current = subcubeOf(geo, pick);
    setSelected(targetOf(pick));
  }, [geo, keys, byDigit, wave, toast, chooseDigit]);

  // ---- making a cube ----------------------------------------------------------------------------------

  const worker = useRef<Worker | null>(null);
  useEffect(() => () => worker.current?.terminate(), []);

  const startPuzzle = useCallback(
    (puzzle: G.Puzzle) => {
      if (gameRef.current && !demo) saveGame(SLOT, gameRef.current, clock.read());
      resetAnim(anim);
      commit(G.newGame(puzzle, geo.cellCount));
      clock.reset(0);
      cascade.current = { waves: 0, cells: 0 };
      setSelected(-1);
      setHint(null);
      setCelebrating(false);
    },
    [anim, geo, clock, commit, demo],
  );

  const make = useCallback(
    (seed: number) => {
      worker.current?.terminate();
      const w = new Worker(new URL('../generate.worker.ts', import.meta.url), { type: 'module' });
      worker.current = w;
      setMakeError(null);
      setMaking(0);
      w.onmessage = (event: MessageEvent<WorkerReply>) => {
        const reply = event.data;
        if (reply.type === 'progress') return setMaking(reply.done);
        w.terminate();
        worker.current = null;
        setMaking(null);
        if (reply.type === 'made') startPuzzle(reply.puzzle);
        else setMakeError(reply.message);
      };
      w.onerror = (e) => {
        setMaking(null);
        setMakeError(e.message || 'The worker failed.');
      };
      const request: WorkerRequest = { type: 'make', kind: 'cube', level: 'keymoves', breadth: 'minimal', seed };
      w.postMessage(request);
    },
    [startPuzzle],
  );

  // a cube named in the address is made on arrival
  useEffect(() => {
    if (demo) make(demo.seed);
  }, [demo, make]);

  // ---- the keyboard -----------------------------------------------------------------------------------

  const keysDown = useRef<(e: KeyboardEvent) => void>(() => undefined);
  keysDown.current = (e: KeyboardEvent) => {
    if (!game) return;
    // where the key was pressed: on the window, a key pressed in the lab's shadow root is the host's
    const target = (e.composedPath()[0] ?? null) as HTMLElement | null;
    if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) return;
    wakeAudio();
    const digitKey = /^(Digit|Numpad)([1-9])$/.exec(e.code);
    if (digitKey && !e.ctrlKey && !e.metaKey) {
      e.preventDefault();
      return chooseDigit(Number(digitKey[2]));
    }
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z') {
      e.preventDefault();
      return undoMove();
    }
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    switch (e.key) {
      case 'ArrowLeft':
        e.preventDefault();
        return store.turn(-0.2, 0);
      case 'ArrowRight':
        e.preventDefault();
        return store.turn(0.2, 0);
      case 'ArrowUp':
        e.preventDefault();
        return store.turn(0, -0.15);
      case 'ArrowDown':
        e.preventDefault();
        return store.turn(0, 0.15);
      case 'Enter':
      case ' ':
        e.preventDefault();
        return act(selected, striking);
      case 'Delete':
      case 'Backspace':
        e.preventDefault();
        return act(selected, true);
      case 'Escape':
        // the hint first, then the close-up
        if (hint) return setHint(null);
        return setSelected(-1);
    }
    switch (e.key.toLowerCase()) {
      case 'x':
        return act(selected, true);
      case 'm':
        return setStriking((s) => !s);
      case 'z':
      case 'u':
        return undoMove();
      case 'h':
        return askHint();
      case 'n':
        return nextMove();
      case 's':
        return setSettings((s) => ({ ...s, spread: !s.spread }));
      case 'r':
        return setSettings((s) => ({ ...s, spin: !s.spin }));
    }
  };
  useEffect(() => {
    const listener = (e: KeyboardEvent) => keysDown.current(e);
    window.addEventListener('keydown', listener);
    return () => window.removeEventListener('keydown', listener);
  }, []);

  // ---- what is drawn ----------------------------------------------------------------------------------

  const lit = byDigit[digit - 1]!;
  const sceneState: SceneState | null = useMemo(
    () =>
      game && cand
        ? {
            geo,
            values: game.board.values,
            givens: game.givens,
            cand,
            digit,
            selected,
            help: settings.help,
            lit: settings.help === 'off' ? [] : lit,
            hint,
            anim,
            focus: selected >= 0 ? geo.cellSubcube[selected]! : -1,
          }
        : null,
    [geo, game, cand, digit, selected, settings.help, lit, hint, anim],
  );

  const stats = useMemo(() => summarise(game?.log ?? []), [game?.log]);
  const copyLog = useCallback(() => {
    if (!game) return;
    const record = {
      view: 'space',
      kind: game.puzzle.kind,
      level: game.puzzle.level,
      seed: game.puzzle.seed,
      clues: game.givens.reduce((n, v) => n + (v ? 1 : 0), 0),
      rating: game.puzzle.rating,
      elapsedMs: clock.read(),
      summary: stats,
      log: game.log,
      givens: game.puzzle.givens,
    };
    void navigator.clipboard?.writeText(JSON.stringify(record)).then(
      () => toast('Log copied', 'info'),
      () => toast('The clipboard said no', 'bad'),
    );
  }, [game, clock, stats, toast]);

  const filled = placedOf.reduce((n, k, d) => (d ? n + k : n), 0);
  const digitsDone = DIGITS.filter((d) => placedOf[d] === 81).length;
  const subcubesDone = values ? geo.subcubes.filter((sc) => sc.cells.every((c) => values[c])).length : 0;
  const sub = selected >= 0 ? geo.subcubes[geo.cellSubcube[selected]!]! : null;
  const here = sub && values && cand ? subcubeDigit(sub, values, cand, digit) : null;
  const help = settings.help;

  let status: string;
  if (!game) status = '';
  else if (solved) status = 'Complete';
  else if (wave.length > 0) status = 'Filling in the singles…';
  else if (!keys) status = 'Looking for key moves…';
  else if (help === 'off') status = 'Your move';
  else if (keys.blind) status = 'No one move sets anything off: strike two together';
  else status = `${keys.moves.length} key move${keys.moves.length === 1 ? '' : 's'} on offer · ${lit.length} for this colour`;

  return (
    <div className="space">
      <header className="topbar">
        {links.home !== undefined && (
          <a href={links.home} className="home-link" title="Back to the app">
            <span aria-hidden="true">‹</span> Home
          </a>
        )}
        <div className="brand">
          <span className="brand-mark" aria-hidden="true">
            ◈
          </span>
          Cube lab <span className="tag">C1 prototype</span>
        </div>
        <nav className="kind-switch" aria-label="View">
          <a href={links.planes} className="view-link" onClick={() => saveNow.current()}>
            Planes
          </a>
          <a href={links.space} className="view-link on" aria-current="page">
            Space
          </a>
        </nav>
        {game && (
          <div className="progress-strip" title={`${filled} of 729 cells`}>
            <div className="bar">
              <div style={{ width: `${(100 * filled) / 729}%` }} />
            </div>
            <span>
              <strong>{filled}</strong>/729 cells
            </span>
            <span>
              <strong>{subcubesDone}</strong>/27 sub-cubes
            </span>
            <span>
              <strong>{digitsDone}</strong>/9 digits
            </span>
            <span>
              <strong>{stats.keyMoves}</strong> key moves
            </span>
          </div>
        )}
        <div className="top-right">
          {game && <ClockText clock={clock} className="clock" title="Time on this puzzle" />}
          {game && <span className="level-tag">key moves · 3D</span>}
          <button type="button" className="new" onClick={() => make(Math.floor(Math.random() * 2 ** 31))} disabled={making !== null}>
            New cube
          </button>
          <ThemeToggle preference={theme.preference} resolved={theme.resolved} onCycle={theme.cycle} />
        </div>
      </header>

      <main className={`space-main ${game ? '' : 'is-empty'}`}>
        <section className="space-stage" aria-label="The cube">
          {sceneState && (
            <View3D
              kind="cube"
              state={sceneState}
              store={store}
              spread={settings.spread}
              theme={theme.resolved}
              label={`The whole cube, showing where ${digit} is and can go. Drag to turn it, click a cell to bring its sub-cube up close.`}
              onCell={onCubeCell}
            />
          )}
          {game && (
            <div className={`space-status ${keys && !keys.blind && wave.length === 0 && !solved ? 'is-turn' : ''}`} aria-live="polite">
              <span className="space-swatch" style={{ ['--digit' as string]: `var(--symbol-${digit})` }} />
              {status}
            </div>
          )}
          {game && sub && (
            <button type="button" className="space-whole" onClick={() => setSelected(-1)} title="Show every cell again (Esc, or click on nothing)">
              Whole cube <kbd>Esc</kbd>
            </button>
          )}
          {game && (
            <p className="space-keys">
              {sub
                ? 'only the cells the sub-cube sees · click a box to move there · click on nothing for the whole cube · double-click plays a cell'
                : 'drag turns · wheel zooms · point to see a cell’s reach · click a cell to bring its sub-cube close · double-click plays it'}
            </p>
          )}
          {(!game || making !== null) && (
            <div className="space-make" role="dialog" aria-label="New cube">
              <h1>
                Sudoku <em>in space</em>
              </h1>
              <p>
                27 Sudokus through one another, seen one colour at a time. Every single fills itself; you find the moves that set the
                cube falling again — most of them the sub-cube rule: in every 3×3×3 block, each digit sits three times, once in every
                layer along each axis.
              </p>
              <button type="button" className="primary" onClick={() => make(Math.floor(Math.random() * 2 ** 31))} disabled={making !== null}>
                {making !== null ? 'Digging and playing it through…' : 'Make a cube'}
              </button>
              {making !== null && (
                <div className="progress" role="progressbar" aria-valuenow={Math.round(making * 100)} aria-valuemin={0} aria-valuemax={100}>
                  <div style={{ width: `${Math.round(making * 100)}%` }} />
                </div>
              )}
              {makeError && <p className="error">{makeError}</p>}
            </div>
          )}
        </section>

        {game && sceneState && (
          <aside className="space-side">
            <section className={`space-sub ${here ? '' : 'is-empty'}`} aria-label="The selected sub-cube">
              <div className="space-sub-head">
                <strong>{sub ? subcubeName(geo, sub.index).replace(/^the s/, 'S') : 'No sub-cube up close'}</strong>
                {here && (
                  <span className="space-copies" aria-label={`${count(here.placed)} of 3 copies of ${digit} in`}>
                    {[0, 1, 2].map((k) => (
                      <i key={k} className={k < count(here.placed) ? 'in' : ''} style={{ ['--digit' as string]: `var(--symbol-${digit})` }} />
                    ))}
                  </span>
                )}
              </div>
              <div className="space-sub-frame">
              <View3D
                kind="subcube"
                state={sceneState}
                store={store}
                spread={false}
                theme={theme.resolved}
                label={`The selected sub-cube close up, showing ${digit}. Click a candidate to ${striking ? 'strike' : 'place'} it.`}
                onCell={onSubCell}
              />
              {!here && <p className="space-sub-empty">Click a cell in the cube to bring its sub-cube up close.</p>}
              </div>
              <p className="space-rule">
                {!here
                  ? 'The whole cube is on show.'
                  : count(here.placed) === 3
                  ? `All three ${digit}s are in this sub-cube.`
                  : help === 'off'
                    ? `${3 - count(here.placed)} more ${digit} to place here, one in every layer each way.`
                    : `${3 - count(here.placed)} more to place · ${here.survivors} of 36 ways left${here.survivors === 1 ? ': it is decided' : ''}`}
              </p>
            </section>

            <DigitStrip digit={digit} placed={placedOf} keyed={help === 'off' ? null : byDigit} onDigit={chooseDigit} />

            <section className="space-actions">
              <div className="mode-switch" role="radiogroup" aria-label="What a click on a candidate does">
                <button type="button" role="radio" aria-checked={!striking} className={!striking ? 'on' : ''} onClick={() => setStriking(false)}>
                  Place
                </button>
                <button type="button" role="radio" aria-checked={striking} className={striking ? 'on strike' : ''} onClick={() => setStriking(true)}>
                  Strike <kbd>M</kbd>
                </button>
              </div>
              <div className="space-buttons">
                <button type="button" onClick={undoMove} disabled={game.history.length === 0}>
                  Undo <kbd>Z</kbd>
                </button>
                <button type="button" onClick={askHint} disabled={solved}>
                  Hint <kbd>H</kbd>
                </button>
                <button type="button" onClick={nextMove} disabled={help === 'off' || solved} title="To a sub-cube with a key move (N)">
                  Next <kbd>N</kbd>
                </button>
              </div>
              <p className="space-cell">
                {selected >= 0 ? `Selected ${cellName(geo, selected)}` : 'Nothing selected'}
                {selected >= 0 && game.board.values[selected] ? (
                  <span className="space-swatch" style={{ ['--digit' as string]: `var(--symbol-${game.board.values[selected]})` }} title={String(game.board.values[selected])} />
                ) : null}
              </p>
            </section>

            {hint && (
              <section className={`hint-card tier-edge-${hint.tier}`} aria-live="polite">
                <header>
                  <span className={`tier-dot tier-${hint.tier}`} />
                  <strong>{hint.technique}</strong>
                  <button type="button" className="close" aria-label="Put the hint away" onClick={() => setHint(null)}>
                    ×
                  </button>
                </header>
                <p>{describe(geo, hint, 'The close-up shows them.')}</p>
                <button type="button" className="apply" onClick={applyHint}>
                  {hint.place ? `Place the ${hint.place.digit}` : `Strike ${hint.eliminate.length} candidate${hint.eliminate.length === 1 ? '' : 's'}`}
                </button>
              </section>
            )}

            <section className="settings">
              <h2>Help</h2>
              <div className="help-levels" role="radiogroup" aria-label="How much the cube shows">
                {HELP.map((h) => (
                  <button
                    key={h.id}
                    type="button"
                    role="radio"
                    aria-checked={help === h.id}
                    className={help === h.id ? 'on' : ''}
                    onClick={() => setSettings((s) => ({ ...s, help: h.id }))}
                    title={h.blurb}
                  >
                    {h.name}
                  </button>
                ))}
              </div>
              <p className="help-blurb">{HELP.find((h) => h.id === help)!.blurb}</p>
              <label className="check">
                <input type="checkbox" checked={settings.spread} onChange={(e) => setSettings((s) => ({ ...s, spread: e.target.checked }))} /> Pull the
                sub-cubes apart <kbd>S</kbd>
              </label>
              <label className="check">
                <input type="checkbox" checked={settings.spin} onChange={(e) => setSettings((s) => ({ ...s, spin: e.target.checked }))} /> Turn slowly
                when left alone <kbd>R</kbd>
              </label>
              <label className="check">
                <input type="checkbox" checked={settings.sound} onChange={(e) => setSettings((s) => ({ ...s, sound: e.target.checked }))} /> Sound
              </label>
            </section>

            <PlaytestPanel stats={stats} onCopy={copyLog} />
            <p className="keys">
              <kbd>1</kbd>–<kbd>9</kbd> colour · <kbd>Enter</kbd> play the selected cell · <kbd>X</kbd> strike it · arrows turn
            </p>
          </aside>
        )}
      </main>

      <div className="toasts" aria-live="polite">
        {toasts.map((t) => (
          <div key={t.id} className={`toast toast-${t.tone}`}>
            {t.text}
          </div>
        ))}
      </div>

      {celebrating && game && (
        <>
          <Fireworks />
          <div className="finale" role="dialog" aria-label="Solved">
            <h2>The cube is complete</h2>
            <p className="finale-time">{formatDuration(clock.read())}</p>
            <dl>
              <dt>Key moves</dt>
              <dd>{stats.keyMoves}</dd>
              <dt>Strikes</dt>
              <dd>{stats.strikes}</dd>
              <dt>Mistakes</dt>
              <dd>{game.mistakes}</dd>
              <dt>Hints</dt>
              <dd>{game.hints}</dd>
            </dl>
            <div className="finale-actions">
              <button type="button" className="primary" onClick={() => make(Math.floor(Math.random() * 2 ** 31))}>
                Another one
              </button>
              <button type="button" onClick={() => setCelebrating(false)}>
                Admire it
              </button>
            </div>
          </div>
        </>
      )}
    </div>
  );
}

/**
 * The nine colours: which one the cubes show, how far each digit has got (a ring that fills as its
 * 81 copies go in), and — with help on — which have a key move waiting.
 */
const DigitStrip = memo(function DigitStrip({
  digit,
  placed,
  keyed,
  onDigit,
}: {
  digit: number;
  placed: readonly number[];
  keyed: readonly (readonly Move[])[] | null;
  onDigit: (d: number) => void;
}) {
  return (
    <section className="digit-strip" role="radiogroup" aria-label="The digit on show">
      {DIGITS.map((d) => {
        const n = placed[d] ?? 0;
        const moves = keyed?.[d - 1]?.length ?? 0;
        return (
          <button
            key={d}
            type="button"
            role="radio"
            aria-checked={digit === d}
            className={`digit-chip ${digit === d ? 'on' : ''} ${n === 81 ? 'done' : ''} ${moves ? 'keyed' : ''}`}
            style={{ ['--digit' as string]: `var(--symbol-${d})`, ['--filled' as string]: `${(n / 81) * 360}deg` }}
            onClick={() => onDigit(d)}
            title={`${d}: ${n} of 81 in${moves ? ` · ${moves} key move${moves === 1 ? '' : 's'}` : ''} (${d})`}
          >
            <span className="digit-chip-ring" aria-hidden="true" />
            <span className="digit-chip-n">{d}</span>
          </button>
        );
      })}
    </section>
  );
});
