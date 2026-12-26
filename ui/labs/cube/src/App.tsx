import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ThemeToggle, formatDuration } from '@multisudoku/shared';
import { AXIS_NAMES, cellAt, coordsOf, geometryOf, type Axis, type Geometry, type Kind } from './model/geometry';
import * as G from './model/game';
import type { Move, Tier } from './model/moves';
import { summarise } from './model/playtest';
import { chainFrom } from './model/chain';
import { nextWave, waveBeat, type AutoFill } from './model/autofill';
import { derive, focusOf, pickHint, pickKeyMove, tierOfPlacement, type HelpLevel } from './view/derive';
import { useFx } from './view/fx';
import { CubeBoard, CubeCorner, PLANE_FOR_AXIS, SurfaceBoard, cubePanels, netPanels, step } from './view/Boards';
import type { BoardState } from './view/Panel';
import { Navigator } from './view/Navigator';
import { Overview3D } from './view/Overview3D';
import { SubcubeView } from './view/SubcubeView';
import { Pad } from './view/Pad';
import { HintCard, Legend, PlaytestPanel, SettingsPanel, cellName } from './view/Side';
import { NewGame } from './view/NewGame';
import { Fireworks } from './view/Fireworks';
import { play, setSoundEnabled, wakeAudio } from './sound';
import { loadGame, loadSettings, saveGame, saveSettings, type Corner, type Settings } from './storage';
import { demoFromUrl } from './demo';
import { walk } from './model/solver';
import { ClockText, useClock } from './clock';
import { useFrame } from './frame';

/**
 * The lab: one puzzle at a time, of either shape, with the board's help as loud or as quiet as the
 * player likes.
 *
 * The rewards are the point of the exercise as much as the views are. The plan's guess is that the
 * cube is tedious where it is a search and satisfying where it cascades, so every placement here
 * is made to be seen spreading: the candidates it takes fall out of its 36 peers in a ripple, a line
 * or a box that fills sweeps gold, a slice that fills rings out from the cell and turns gold in the
 * 3D cage, the slices a move has just opened up chime and pulse in the navigator, and quick correct
 * moves build a combo that climbs the scale.
 *
 * With auto-fill on singles — always, on a key-move puzzle — the board fills itself in waves after
 * every move, and the player's part is the move that sets the next wave going.
 */

const COMBO_MS = 12_000;

/** The beat between two links of a chain reaction: quick enough to read as one event, slow enough to follow. */
const CHAIN_BEAT_MS = 170;

interface Toast {
  id: number;
  text: string;
  tone: 'good' | 'bad' | 'info' | 'gold';
}

function centre(geo: Geometry): number {
  return geo.kind === 'cube' ? cellAt(geo, [4, 4, 4]) : cellAt(geo, [4, 4, 0]);
}

function distance(geo: Geometry, a: number, b: number): number {
  const p = coordsOf(geo, a);
  const q = coordsOf(geo, b);
  return Math.hypot(p[0] - q[0], p[1] - q[1], p[2] - q[2]);
}

/** The axis a plane looks down: the one its slices are perpendicular to. */
const AXIS_FOR_PLANE: Record<string, Axis> = { xy: 2, zy: 0, xz: 1 };

export function App() {
  const { theme, links } = useFrame();
  const [settings, setSettings] = useState<Settings>(loadSettings);
  const kind = settings.kind;
  const geo = geometryOf(kind);

  const [demo] = useState(demoFromUrl);
  const [initial] = useState(() => (demo ? null : loadGame(kind, geo.cellCount)));
  const [game, setGame] = useState<G.Game | null>(initial?.game ?? null);
  const [choosing, setChoosing] = useState(initial === null);
  const [selected, setSelected] = useState(() => centre(geo));
  const [active, setActive] = useState(kind === 'cube' ? 'xy' : 'front');
  const [striking, setStriking] = useState(false);
  const [pinnedLens, setPinnedLens] = useState(0);
  const [hint, setHint] = useState<Move | null>(null);
  const [celebrating, setCelebrating] = useState(false);
  const [toasts, setToasts] = useState<Toast[]>([]);
  const [combo, setCombo] = useState({ count: 0, at: 0 });
  const { fx, add: addFx } = useFx();

  const solved = game ? G.isSolved(game) : false;
  const clock = useClock(!!game && !solved && !choosing);
  useEffect(() => {
    if (initial) clock.reset(initial.elapsedMs);
  }, [initial, clock]);

  useEffect(() => {
    setSoundEnabled(settings.sound);
    saveSettings(settings);
  }, [settings]);

  // Saved a moment after every change, and on the way out. A page opened on a demo address saves
  // nothing: following a link to somebody's seed should not cost the game this browser had going.
  // A cascade is a change every beat, so the save waits for it to settle.
  useEffect(() => {
    if (demo) return;
    const timer = window.setTimeout(() => saveGame(kind, game, clock.read()), 600);
    return () => window.clearTimeout(timer);
  }, [kind, game, demo, clock]);
  useEffect(() => {
    if (demo) return;
    const away = () => saveGame(kind, game, clock.read());
    window.addEventListener('pagehide', away);
    return () => window.removeEventListener('pagehide', away);
  }, [kind, game, demo, clock]);
  // and on leaving for the Space view, which unmounts this one
  const saveNow = useRef<() => void>(() => undefined);
  saveNow.current = () => {
    if (!demo) saveGame(kind, game, clock.read());
  };
  useEffect(() => () => saveNow.current(), []);

  const board = game?.board;
  const level = game?.puzzle.level ?? 'beginner';
  const keyMovePuzzle = level === 'keymoves';
  const autofill: AutoFill = keyMovePuzzle ? 'singles' : settings.autofill;
  const derived = useMemo(
    () => (board ? derive(geo, board.values, board.struck, level, autofill === 'singles') : null),
    [geo, board, level, autofill],
  );
  const focus = useMemo(() => focusOf(geo, selected), [geo, selected]);
  const lens = pinnedLens || (board?.values[selected] ?? 0);

  // A hint is about the board it was asked of.
  useEffect(() => setHint(null), [board]);

  // A combo runs out by itself.
  useEffect(() => {
    if (!combo.at) return;
    const timer = window.setTimeout(() => setCombo((c) => (c.at === combo.at ? { count: 0, at: 0 } : c)), COMBO_MS);
    return () => window.clearTimeout(timer);
  }, [combo.at]);

  // ---- feedback ---------------------------------------------------------------------------------

  const nextToast = useRef(1);
  const toast = useCallback((text: string, tone: Toast['tone'] = 'info') => {
    const id = nextToast.current++;
    setToasts((list) => [...list.slice(-3), { id, text, tone }]);
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 2600);
  }, []);

  /** Left to right in the stereo by where the cell is across the cube. */
  const panOf = useCallback((cell: number) => (coordsOf(geo, cell)[0] / 8 - 0.5) * 1.2, [geo]);

  // After a placement, the slices that had nothing to do and now have something: the cascade made
  // visible beyond the planes on screen.
  const before = useRef<(Tier | null)[] | null>(null);
  useEffect(() => {
    const was = before.current;
    before.current = null;
    if (!was || !derived || settings.help === 'off' || autofill === 'singles') return;
    const opened = derived.slices
      .map((s, i) => (s.tier !== null && !s.complete && was[i] === null ? i : -1))
      .filter((i) => i >= 0);
    if (opened.length === 0) return;
    addFx({ kind: 'unlock', cells: [], delays: [], digit: 0, slices: opened });
    window.setTimeout(() => play('unlock', { step: opened.length }), 260);
    if (kind === 'cube') {
      const names = opened.map((i) => `${AXIS_NAMES[geo.slices[i]!.axis]} ${geo.slices[i]!.at + 1}`);
      toast(`Opened ${names.length === 1 ? 'slice' : 'slices'} ${names.join(', ')}`, 'info');
    }
  }, [derived, addFx, geo, kind, settings.help, autofill, toast]);

  // ---- actions ----------------------------------------------------------------------------------

  // The game as it stands right now, ahead of the next render. A chain reaction writes into the
  // game a beat at a time while the player may already be making the next move, so every action
  // reads from here and commits through here, rather than from a render's snapshot that one of the
  // two would then overwrite.
  const gameRef = useRef(game);
  gameRef.current = game;
  const commit = useCallback((next: G.Game) => {
    gameRef.current = next;
    setGame(next);
  }, []);

  /**
   * Everything a digit going in sets off on screen and in the speakers, `delay` ms from now: the
   * candidates it takes from its peers, the houses and slices it completes, the digit if it was the
   * last of its kind, and the finale if it was the last of all.
   */
  const announce = useCallback(
    (after: Uint8Array, solution: Uint8Array, cells: readonly number[], delay: number) => {
      const origin = cells[0]!;
      const pan = panOf(origin);
      const houses = new Set<number>();
      const slices = new Set<number>();
      const digits = new Set<number>();
      for (const cell of cells) {
        const done = G.completedBy(geo, after, solution, cell);
        for (const h of done.houses) houses.add(h);
        for (const s of done.slices) slices.add(s);
        if (done.digit) digits.add(done.digit);
      }

      // the houses as one sweep: a wave of a cascade can finish dozens at once
      if (houses.size > 0) {
        const swept = new Set<number>();
        for (const h of houses) for (const c of geo.houses[h]!.cells) swept.add(c);
        const list = [...swept];
        addFx({ kind: 'house', cells: list, delays: list.map((c) => delay + 140 + distance(geo, origin, c) * 60), digit: 0, slices: [] });
        window.setTimeout(() => play('house', { step: Math.min(houses.size - 1, 6), pan }), delay + 140);
      }
      if (slices.size > 0) {
        for (const s of slices) {
          const list = [...geo.slices[s]!.cells];
          addFx({ kind: 'slice', cells: list, delays: list.map((c) => delay + 220 + distance(geo, origin, c) * 75), digit: 0, slices: [s] });
        }
        const finished = geo.slices.filter((sl) => sl.cells.every((c) => after[c])).length;
        const names = [...slices].map((s) => `${AXIS_NAMES[geo.slices[s]!.axis]} ${geo.slices[s]!.at + 1}`);
        const noun = kind === 'cube' ? 'Slice' : 'Face';
        window.setTimeout(
          () => toast(`${names.length === 1 ? noun : `${noun}s`} ${names.join(', ')} complete: ${finished} of ${geo.slices.length}`, 'gold'),
          delay,
        );
        window.setTimeout(() => play('slice'), delay + 300);
      }
      for (const digit of digits) {
        const list: number[] = [];
        after.forEach((v, c) => v === digit && list.push(c));
        addFx({ kind: 'digit', cells: list, delays: list.map((c) => delay + 400 + distance(geo, origin, c) * 40), digit, slices: [] });
        window.setTimeout(() => {
          play('digit');
          toast(`Every ${digit} is in`, 'gold');
        }, delay + 500);
      }
      if (after.every((v, i) => v === solution[i])) {
        window.setTimeout(() => {
          addFx({ kind: 'solved', cells: [], delays: [], digit: 0, slices: [] });
          play('solved');
        }, delay + 700);
        window.setTimeout(() => setCelebrating(true), delay + 900);
      }
    },
    [geo, kind, panOf, addFx, toast],
  );

  /**
   * Everything a digit going in sets off on screen and in the speakers, `delay` ms from now: the
   * candidates it takes from its peers, the houses and slices it completes, the digit if it was the
   * last of its kind, and the finale if it was the last of all.
   */
  const celebrate = useCallback(
    (before: Uint8Array, after: Uint8Array, solution: Uint8Array, cell: number, digit: number, delay: number) => {
      // the peers that lose the digit: empty, and not already kept from it by a peer of their own
      const lost = [...geo.peers[cell]!].filter((p) => !before[p] && !geo.peers[p]!.some((q) => before[q] === digit));
      addFx({ kind: 'cascade', cells: lost, delays: lost.map((p) => delay + 80 + distance(geo, cell, p) * 55), digit, slices: [] });
      announce(after, solution, [cell], delay);
    },
    [geo, addFx, announce],
  );

  /**
   * The chain a placement sets off (`chain.ts`), written in one link at a time, each a beat after
   * the last and a step higher on the scale. Every link is a full house, so every link lights a
   * house. Once the last is in, the slices the whole move opened up are announced.
   */
  const runChain = useCallback(
    (start: G.Game, cell: number, step: number, tiersBefore: (Tier | null)[]) => {
      const links = chainFrom(geo, start.board.values, cell);
      if (links.length === 0) {
        before.current = tiersBefore;
        return;
      }
      let values = start.board.values;
      links.forEach((link, i) => {
        const was = values;
        values = values.slice();
        values[link.cell] = link.digit;
        const at = CHAIN_BEAT_MS * (i + 1);
        window.setTimeout(() => {
          const current = gameRef.current;
          if (!current || current.puzzle !== start.puzzle || current.board.values[link.cell]) return;
          if (i === links.length - 1) before.current = tiersBefore;
          commit(G.autoPlace(current, link.cell, link.digit, clock.read()));
          addFx({ kind: 'place', cells: [link.cell], delays: [0], digit: link.digit, slices: [] });
          play('place', { step: Math.min(step + i + 1, 10), pan: panOf(link.cell) });
        }, at);
        celebrate(was, values, start.solution, link.cell, link.digit, at);
      });
      if (links.length >= 2) window.setTimeout(() => toast(`Chain reaction ×${links.length}`, 'gold'), CHAIN_BEAT_MS * links.length);
    },
    [geo, clock, commit, addFx, panOf, celebrate, toast],
  );

  /**
   * Auto-fill on singles: whenever the board holds a single of any kind, the next wave of them goes
   * in a beat later, all at once, and the board that leaves is looked at again — until a wave comes
   * up empty and it is the player's turn. Watching the board rather than the player's moves is what
   * makes everything else come right by itself: the opening cascade from the clues, a move made in
   * the middle of a cascade, an Undo that lands mid-cascade, a strike that leaves a naked single.
   */
  const cascade = useRef({ waves: 0, cells: 0 });
  useEffect(() => {
    if (autofill !== 'singles' || !game || !derived || solved) return;
    const wave = nextWave(derived.moves);
    if (wave.length === 0) {
      const { waves, cells } = cascade.current;
      if (waves > 0 && cells >= 2) toast(`Cascade: ${cells} cells`, 'gold');
      cascade.current = { waves: 0, cells: 0 };
      return;
    }
    const board = game.board;
    const n = cascade.current.waves;
    const timer = window.setTimeout(() => {
      const current = gameRef.current;
      if (!current || current.board !== board) return;
      const next = G.autoPlaceAll(current, wave, clock.read(), geo);
      if (next === current) return;
      cascade.current = { waves: n + 1, cells: cascade.current.cells + wave.length };
      commit(next);
      const cells = wave.map((w) => w.cell);
      addFx({ kind: 'place', cells, delays: cells.map(() => 0), digit: 0, slices: [] });
      play('place', { step: Math.min(n, 10), pan: panOf(cells[0]!) });
      announce(next.board.values, next.solution, cells, 0);
    }, waveBeat(n));
    return () => window.clearTimeout(timer);
  }, [autofill, game, derived, solved, geo, clock, commit, addFx, panOf, announce, toast]);

  const placeDigit = useCallback(
    (cell: number, digit: number) => {
      const current = gameRef.current;
      if (!current || !derived || G.isSolved(current)) return;
      wakeAudio();
      const tier = tierOfPlacement(derived.moves, cell, digit);
      const { game: next, outcome } = G.place(current, cell, digit, settings.mistakes, {
        t: clock.read(),
        tier,
        ready: derived.ready,
      });
      if (outcome === 'nothing') return;
      commit(next);
      const pan = panOf(cell);

      if (outcome === 'bounced') {
        addFx({ kind: 'bounce', cells: [cell], delays: [0], digit, slices: [] });
        play('bounce', { pan });
        setCombo({ count: 0, at: 0 });
        toast(`${digit} does not go there`, 'bad');
        return;
      }

      const now = performance.now();
      const count = now - combo.at < COMBO_MS ? combo.count + 1 : 1;
      setCombo({ count, at: now });
      play('place', { step: Math.min(count - 1, 10), pan });
      addFx({ kind: 'place', cells: [cell], delays: [0], digit, slices: [] });
      celebrate(current.board.values, next.board.values, next.solution, cell, digit, 0);

      const tiersBefore = derived.slices.map((s) => s.tier);
      if (autofill === 'chains') runChain(next, cell, count - 1, tiersBefore);
      else if (autofill === 'off') before.current = tiersBefore;
    },
    [derived, settings.mistakes, autofill, clock, commit, panOf, addFx, toast, combo, celebrate, runChain],
  );

  const strike = useCallback(
    (cell: number, digit: number) => {
      const current = gameRef.current;
      if (!current || G.isSolved(current) || current.board.values[cell]) return;
      wakeAudio();
      const { game: next, outcome } = G.toggleStrike(current, cell, digit, settings.mistakes, clock.read());
      if (outcome === 'nothing') return;
      commit(next);
      if (outcome === 'bounced') {
        addFx({ kind: 'bounce', cells: [cell], delays: [0], digit, slices: [] });
        play('bounce', { pan: panOf(cell) });
        toast(`${digit} is the answer there`, 'bad');
      } else {
        play(outcome === 'struck' ? 'strike' : 'erase', { pan: panOf(cell) });
      }
    },
    [settings.mistakes, clock, commit, addFx, panOf, toast],
  );

  const eraseCell = useCallback(() => {
    const current = gameRef.current;
    if (!current) return;
    const { game: next, outcome } = G.erase(current, selected, clock.read());
    if (outcome === 'nothing') return;
    commit(next);
    play('erase', { pan: panOf(selected) });
  }, [selected, clock, commit, panOf]);

  const undoMove = useCallback(() => {
    const current = gameRef.current;
    if (!current || current.history.length === 0) return;
    commit(G.undo(current, clock.read()));
    play('erase');
  }, [clock, commit]);

  const onDigit = useCallback(
    (digit: number, strikeIt = striking) => {
      if (strikeIt) strike(selected, digit);
      else placeDigit(selected, digit);
    },
    [striking, strike, placeDigit, selected],
  );

  // The pad's handlers, steady across renders so the pad redraws only when what it shows changes.
  const latestDigit = useRef(onDigit);
  latestDigit.current = onDigit;
  const padDigit = useCallback((digit: number) => latestDigit.current(digit), []);
  const latestErase = useRef(eraseCell);
  latestErase.current = eraseCell;
  const padErase = useCallback(() => latestErase.current(), []);

  // ---- moving about -----------------------------------------------------------------------------

  const pick = useCallback((cell: number, panel: string) => {
    setSelected(cell);
    setActive(panel);
  }, []);

  /** A cell picked in the 3D cube or the sub-cube close-up, which belong to no plane. */
  const pickAnywhere = useCallback(
    (cell: number) => {
      setSelected(cell);
      if (geo.kind === 'surface') {
        const face = netPanels(geo).find((n) => geo.slices[n.slice]!.cells.includes(cell));
        if (face) setActive(face.key);
      }
    },
    [geo],
  );

  const setCorner = useCallback((corner: Corner) => setSettings((s) => ({ ...s, corner })), []);

  /** Into a slice, keeping the selection's place along the other two axes. */
  // Read through a ref rather than closed over: jumpTo is every navigator thumbnail's click handler,
  // and a handler that changed with the selection redrew all 27 of them, 81 squares each, on every
  // click of the board — the largest single cost there was.
  const selectedRef = useRef(selected);
  selectedRef.current = selected;
  const jumpTo = useCallback(
    (slice: number) => {
      const s = geo.slices[slice]!;
      const p = coordsOf(geo, selectedRef.current);
      p[s.axis] = s.at;
      const cell = cellAt(geo, p);
      if (cell >= 0) setSelected(cell);
      if (geo.kind === 'cube') setActive(PLANE_FOR_AXIS[s.axis]);
      else setActive(netPanels(geo).find((n) => n.slice === slice)?.key ?? 'front');
      addFx({ kind: 'unlock', cells: [], delays: [], digit: 0, slices: [slice] });
    },
    [geo, addFx],
  );

  const lastJump = useRef(-1);
  /** The next slice with the easiest kind of move on offer — or of the kind asked for. */
  const nextSlice = useCallback(
    (tier?: Tier) => {
      if (!derived) return;
      const open = derived.slices
        .map((s, i) => ({ s, i }))
        .filter(({ s }) => s.tier !== null && !s.complete && (tier === undefined || s.tier === tier));
      if (open.length === 0) {
        toast('Nothing the board can see. A harder technique is needed here.', 'info');
        return;
      }
      const best = Math.min(...open.map(({ s }) => s.tier!));
      const pool = open.filter(({ s }) => s.tier === best).map(({ i }) => i);
      const target = pool.find((i) => i > lastJump.current) ?? pool[0]!;
      lastJump.current = target;
      jumpTo(target);
    },
    [derived, jumpTo, toast],
  );

  const askHint = useCallback(() => {
    const current = gameRef.current;
    if (!current || !derived || G.isSolved(current)) return;
    const move = autofill === 'singles' ? pickKeyMove(geo, current.board.values, derived, selected) : pickHint(geo, derived.moves, selected);
    if (!move) {
      toast('Nothing the board can see. A harder technique is needed here.', 'info');
      return;
    }
    commit(G.noteHint(current, clock.read()));
    setHint(move);
    play('hint');
    const target = move.place?.cell ?? move.eliminate[0]?.cell ?? move.cells[0]!;
    setSelected(target);
    if (geo.kind === 'cube') {
      const slice = geo.slices[move.slices[0] ?? geo.cellSlices[target]![0]!]!;
      setActive(PLANE_FOR_AXIS[slice.axis]);
    } else {
      const face = netPanels(geo).find((n) => geo.slices[n.slice]!.cells.includes(target));
      if (face) setActive(face.key);
    }
  }, [derived, geo, selected, autofill, clock, toast, commit]);

  const applyHint = useCallback(() => {
    const current = gameRef.current;
    if (!hint || !current) return;
    if (hint.place) placeDigit(hint.place.cell, hint.place.digit);
    else {
      commit(G.strikeAll(current, hint.eliminate, clock.read()));
      play('strike');
    }
  }, [hint, placeDigit, clock, commit]);

  // ---- starting and switching ---------------------------------------------------------------------

  const startPuzzle = useCallback(
    (puzzle: G.Puzzle) => {
      const g = geometryOf(puzzle.kind);
      if (game && !demo) saveGame(kind, game, clock.read());
      // a key-move cube opens on the close-up, where its moves are worked out
      setSettings((s) => ({ ...s, kind: puzzle.kind, corner: puzzle.level === 'keymoves' ? 'subcube' : s.corner }));
      let fresh = G.newGame(puzzle, g.cellCount);
      // a demo arrives part-played: the first moves of the solve, as if somebody had made them
      if (demo?.fill && puzzle.seed === demo.seed && puzzle.kind === demo.kind) {
        const steps = walk(g, fresh.givens, puzzle.level).steps.filter((s) => s.cell >= 0).slice(0, demo.fill);
        const values = fresh.board.values.slice();
        for (const s of steps) values[s.cell] = fresh.solution[s.cell]!;
        fresh = { ...fresh, board: { ...fresh.board, values } };
      }
      commit(fresh);
      clock.reset(0);
      cascade.current = { waves: 0, cells: 0 };
      setSelected(centre(g));
      setActive(puzzle.kind === 'cube' ? 'xy' : 'front');
      setChoosing(false);
      setCelebrating(false);
      setCombo({ count: 0, at: 0 });
      setPinnedLens(0);
    },
    [game, kind, clock, commit, demo],
  );

  const switchKind = useCallback(
    (next: Kind) => {
      if (next === kind) return;
      if (!demo) saveGame(kind, game, clock.read());
      const g = geometryOf(next);
      const loaded = loadGame(next, g.cellCount);
      setSettings((s) => ({ ...s, kind: next }));
      gameRef.current = loaded?.game ?? null;
      setGame(loaded?.game ?? null);
      clock.reset(loaded?.elapsedMs ?? 0);
      setSelected(centre(g));
      setActive(next === 'cube' ? 'xy' : 'front');
      setChoosing(!loaded);
      setCelebrating(false);
      setPinnedLens(0);
    },
    [kind, game, clock, demo],
  );

  // ---- the keyboard -------------------------------------------------------------------------------

  const keys = useRef<(e: KeyboardEvent) => void>(() => undefined);
  keys.current = (e: KeyboardEvent) => {
    if (choosing || !game) return;
    // where the key was pressed: on the window, a key pressed in the lab's shadow root is the host's
    const target = (e.composedPath()[0] ?? null) as HTMLElement | null;
    if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) return;
    wakeAudio();

    const digit = /^(Digit|Numpad)([1-9])$/.exec(e.code);
    if (digit && !e.ctrlKey && !e.metaKey) {
      e.preventDefault();
      const d = Number(digit[2]);
      if (e.altKey) setPinnedLens((l) => (l === d ? 0 : d));
      else onDigit(d, striking !== e.shiftKey);
      return;
    }

    const panels = kind === 'cube' ? cubePanels(geo, selected) : netPanels(geo);
    const move = (dr: number, dc: number) => {
      e.preventDefault();
      const to = step(geo, panels, active, selected, dr, dc);
      setSelected(to.cell);
      setActive(to.panel);
    };

    switch (e.key) {
      case 'ArrowUp':
        return move(-1, 0);
      case 'ArrowDown':
        return move(1, 0);
      case 'ArrowLeft':
        return move(0, -1);
      case 'ArrowRight':
        return move(0, 1);
      case 'PageUp':
      case 'PageDown': {
        if (kind !== 'cube') return;
        e.preventDefault();
        const spec = panels.find((p) => p.key === active) ?? panels[0]!;
        const axis = geo.slices[spec.slice]!.axis;
        const p = coordsOf(geo, selected);
        p[axis] = Math.max(0, Math.min(8, p[axis] + (e.key === 'PageUp' ? -1 : 1)));
        setSelected(cellAt(geo, p));
        return;
      }
      case 'Backspace':
      case 'Delete':
      case '0':
        e.preventDefault();
        return eraseCell();
      case 'Escape':
        setPinnedLens(0);
        setHint(null);
        return;
    }

    if (e.ctrlKey || e.metaKey) {
      if (e.key.toLowerCase() === 'z') {
        e.preventDefault();
        undoMove();
      }
      return;
    }
    switch (e.key.toLowerCase()) {
      case 'z':
      case 'u':
        return undoMove();
      case 'h':
        return askHint();
      case 'n':
        return nextSlice();
      case 'm':
        return setStriking((s) => !s);
      case 'c':
        return setSettings((s) => ({ ...s, candidates: !s.candidates }));
      case 'v':
        if (kind !== 'cube') return;
        return setCorner(settings.corner === 'subcube' ? 'overview' : 'subcube');
      case 'l':
        return setPinnedLens((l) => (l ? 0 : board?.values[selected] || 0));
    }
  };
  useEffect(() => {
    const listener = (e: KeyboardEvent) => keys.current(e);
    window.addEventListener('keydown', listener);
    return () => window.removeEventListener('keydown', listener);
  }, []);

  // ---- what is drawn --------------------------------------------------------------------------------

  const state: BoardState | null = useMemo(
    () =>
      game && derived
        ? {
            geo,
            values: game.board.values,
            givens: game.givens,
            struck: game.board.struck,
            derived,
            focus,
            selected,
            showCandidates: settings.candidates,
            striking,
            help: settings.help,
            hint,
            fx,
          }
        : null,
    [game, derived, geo, focus, selected, settings.candidates, settings.help, striking, hint, fx],
  );

  const houses = useMemo(() => {
    if (!board) return { lines: 0, boxes: 0, filled: 0 };
    let lines = 0;
    let boxes = 0;
    for (const h of geo.houses) {
      if (h.cells.every((c) => board.values[c])) {
        if (h.kind === 'line') lines++;
        else boxes++;
      }
    }
    let filled = 0;
    for (const v of board.values) if (v) filled++;
    return { lines, boxes, filled };
  }, [geo, board]);

  const stats = useMemo(() => summarise(game?.log ?? []), [game?.log]);

  const copyLog = useCallback(() => {
    if (!game) return;
    const record = {
      kind: game.puzzle.kind,
      level: game.puzzle.level,
      breadth: game.puzzle.breadth,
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

  const values = game?.board.values;
  const givens = game?.givens;
  const overview = useMemo(
    () =>
      values && givens && derived ? (
        <Overview3D
          geo={geo}
          values={values}
          givens={givens}
          derived={derived}
          selected={selected}
          lens={lens}
          fx={fx}
          help={settings.help}
          theme={theme.resolved}
          onPick={pickAnywhere}
        />
      ) : null,
    [geo, values, givens, derived, selected, lens, fx, settings.help, theme.resolved, pickAnywhere],
  );
  const corner = useMemo(() => {
    if (kind !== 'cube' || !values || !givens || !derived) return overview;
    return (
      <CubeCorner
        view={settings.corner}
        onView={setCorner}
        overview={overview}
        subcube={
          // drawn only while it is the one showing: hidden, it would still redraw on every beat
          settings.corner === 'subcube' && (
          <SubcubeView
            geo={geo}
            values={values}
            givens={givens}
            derived={derived}
            selected={selected}
            axis={AXIS_FOR_PLANE[active] ?? 2}
            lens={lens}
            help={settings.help}
            hint={hint}
            onPick={pickAnywhere}
            onLens={setPinnedLens}
          />
          )
        }
      />
    );
  }, [kind, geo, values, givens, derived, selected, active, lens, settings.help, settings.corner, hint, overview, pickAnywhere, setCorner]);

  const onHelp = useCallback((help: HelpLevel) => setSettings((s) => ({ ...s, help })), []);
  const onCandidates = useCallback((candidates: boolean) => setSettings((s) => ({ ...s, candidates })), []);
  const onMistakes = useCallback((mistakes: Settings['mistakes']) => setSettings((s) => ({ ...s, mistakes })), []);
  const onAutofill = useCallback((fill: AutoFill) => setSettings((s) => ({ ...s, autofill: fill })), []);
  const onSound = useCallback((sound: boolean) => setSettings((s) => ({ ...s, sound })), []);

  const comboLive = combo.count >= 2;
  const total = geo.cellCount;
  const lineTotal = geo.houses.filter((h) => h.kind === 'line').length;
  const boxTotal = geo.houses.length - lineTotal;

  return (
    <div className="app" data-kind={kind}>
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
          <a href={links.planes} className="view-link on" aria-current="page">
            Planes
          </a>
          <a href={links.space} className="view-link" title="The key-move cube in 3D, one colour at a time">
            Space
          </a>
        </nav>
        <div className="kind-switch" role="radiogroup" aria-label="Shape">
          {(['cube', 'surface'] as Kind[]).map((k) => (
            <button key={k} type="button" role="radio" aria-checked={kind === k} className={kind === k ? 'on' : ''} onClick={() => switchKind(k)}>
              {k === 'cube' ? 'Cube · 27' : 'Surface · 6'}
            </button>
          ))}
        </div>
        {game && (
          <div className="progress-strip" title={`${houses.filled} of ${total} cells`}>
            <div className="bar">
              <div style={{ width: `${(100 * houses.filled) / total}%` }} />
            </div>
            <span>
              <strong>{houses.filled}</strong>/{total} cells
            </span>
            <span>
              <strong>{derived?.slices.filter((s) => s.complete).length ?? 0}</strong>/{geo.slices.length} {kind === 'cube' ? 'slices' : 'faces'}
            </span>
            <span>
              <strong>{houses.lines}</strong>/{lineTotal} lines
            </span>
            <span>
              <strong>{houses.boxes}</strong>/{boxTotal} boxes
            </span>
          </div>
        )}
        <div className="top-right">
          {game && <ClockText clock={clock} className="clock" title="Time on this puzzle" />}
          {game && (
            <span className="level-tag" title={game.puzzle.rating ? `Hardest technique: ${game.puzzle.rating.hardest}` : undefined}>
              {keyMovePuzzle ? 'key moves' : `${game.puzzle.level} · ${game.puzzle.breadth}`}
            </span>
          )}
          <button type="button" className="new" onClick={() => setChoosing(true)}>
            New puzzle
          </button>
          <ThemeToggle preference={theme.preference} resolved={theme.resolved} onCycle={theme.cycle} />
        </div>
      </header>

      {choosing || !game || !state || !derived ? (
        <NewGame kind={kind} demo={game ? null : demo} canCancel={!!game} onMade={startPuzzle} onCancel={() => setChoosing(false)} />
      ) : (
        <main className={`lab lab-${kind}`}>
          <aside className="left">
            {kind === 'cube' && (
              <Navigator
                geo={geo}
                values={game.board.values}
                derived={derived}
                help={settings.help}
                current={geo.cellSlices[selected]!}
                fx={fx}
                onPick={jumpTo}
              />
            )}
            <Legend derived={derived} help={settings.help} subcubes={geo.subcubes.length > 0} onTier={nextSlice} />

          </aside>

          <section
            className="board"
            aria-label="Board"
            data-lens={lens || undefined}
          >
            {kind === 'cube' ? (
              <CubeBoard state={state} active={active} onPick={pick} onActivate={setActive} overview={corner} />
            ) : (
              <SurfaceBoard state={state} active={active} onPick={pick} onActivate={setActive} overview={corner} />
            )}
          </section>

          <aside className="right">
            <div className={`combo ${comboLive ? 'live' : ''}`} key={combo.at} aria-live="polite">
              {comboLive ? (
                <>
                  <span className="combo-x">×{combo.count}</span>
                  <span className="combo-label">combo</span>
                  <span className="combo-bar" style={{ animationDuration: `${COMBO_MS}ms` }} />
                </>
              ) : (
                <span className="combo-idle">Quick correct moves build a combo</span>
              )}
            </div>

            <section className="selected-cell">
              <div className="sel-name">{cellName(geo, selected)}</div>
              <div className="sel-slices">
                {geo.cellSlices[selected]!.map((s) => {
                  const slice = geo.slices[s]!;
                  const info = derived.slices[s]!;
                  return (
                    <button key={s} type="button" className={`axis-chip axis-${AXIS_NAMES[slice.axis]}`} onClick={() => jumpTo(s)}>
                      {AXIS_NAMES[slice.axis]} {slice.at + 1}
                      {!info.complete && info.tier !== null && settings.help !== 'off' && <span className={`tier-dot tier-${info.tier}`} />}
                      {info.complete && ' ✓'}
                    </button>
                  );
                })}
              </div>
            </section>

            <Pad
              values={game.board.values}
              solution={game.solution}
              striking={striking}
              lens={lens}
              pinned={pinnedLens}
              selectedCandidates={game.board.values[selected] ? 0 : derived.cand[selected]!}
              onDigit={padDigit}
              onMode={setStriking}
              onLens={setPinnedLens}
              onErase={padErase}
              onUndo={undoMove}
              canUndo={game.history.length > 0}
            />

            <div className="help-actions">
              <button type="button" onClick={() => nextSlice()} title="Go to a slice with the easiest move on offer (N)">
                Next slice <kbd>N</kbd>
              </button>
              <button type="button" onClick={askHint} title="Show one move in full (H)">
                Hint <kbd>H</kbd>
              </button>
            </div>
            {hint && <HintCard geo={geo} hint={hint} onApply={applyHint} onClose={() => setHint(null)} />}

            <SettingsPanel
              help={settings.help}
              candidates={settings.candidates}
              mistakes={settings.mistakes}
              autofill={autofill}
              autofillLocked={keyMovePuzzle}
              sound={settings.sound}
              onHelp={onHelp}
              onCandidates={onCandidates}
              onMistakes={onMistakes}
              onAutofill={onAutofill}
              onSound={onSound}
            />
            <PlaytestPanel stats={stats} onCopy={copyLog} />
            <p className="keys">
              <kbd>1</kbd>–<kbd>9</kbd> place · <kbd>⇧</kbd>+digit strike · <kbd>Alt</kbd>+digit lens · arrows move
              {kind === 'cube' && (
                <>
                  {' '}
                  · <kbd>PgUp</kbd>/<kbd>PgDn</kbd> through the cube
                </>
              )}
            </p>
          </aside>
        </main>
      )}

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
            <h2>{kind === 'cube' ? 'The cube is complete' : 'The surface is complete'}</h2>
            <p className="finale-time">{formatDuration(clock.read())}</p>
            <dl>
              {autofill === 'singles' && (
                <>
                  <dt>Key moves</dt>
                  <dd>{stats.keyMoves}</dd>
                </>
              )}
              <dt>Placements</dt>
              <dd>{stats.placements}</dd>
              <dt>Mistakes</dt>
              <dd>{game.mistakes}</dd>
              <dt>Hints</dt>
              <dd>{game.hints}</dd>
            </dl>
            <div className="finale-actions">
              <button type="button" className="primary" onClick={() => setChoosing(true)}>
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
