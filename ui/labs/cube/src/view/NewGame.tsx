import { useEffect, useRef, useState } from 'react';
import type { Kind } from '../model/geometry';
import type { Breadth } from '../model/dig';
import type { Level } from '../model/moves';
import type { Puzzle } from '../model/game';
import type { WorkerReply, WorkerRequest } from '../generate.worker';
import type { Demo } from '../demo';

/**
 * Choosing what to play, and making it.
 *
 * Every puzzle is made here and now, in a worker: a cube dug from a fresh symmetry of the formula
 * cube, at the level asked for, with as much room as asked for. Or pasted: a value string from the
 * experiment's `dig` plays here unchanged.
 */

const KINDS: { id: Kind; name: string; blurb: string }[] = [
  { id: 'cube', name: 'The cube', blurb: '27 Sudokus through one another: 729 cells, each in three of them.' },
  { id: 'surface', name: 'The surface', blurb: 'Six Sudokus on the faces of a box, sharing their edges: 386 cells.' },
];

const LEVELS: { id: Level; name: string; blurb: string; cubeOnly?: boolean }[] = [
  { id: 'beginner', name: 'Beginner', blurb: 'Singles only. No candidates needed, though they help.' },
  { id: 'intermediate', name: 'Intermediate', blurb: 'Naked singles, interactions, pairs and triples.' },
  {
    id: 'keymoves',
    name: 'Key moves',
    blurb: 'The singles fill themselves. You find the moves that set them off again — the sub-cube rule above all.',
    cubeOnly: true,
  },
];

const BREADTHS: { id: Breadth; name: string; blurb: string }[] = [
  { id: 'minimal', name: 'Minimal', blurb: 'As few clues as the level allows. Narrow: it can come down to one move.' },
  { id: 'gentle', name: 'Gentle', blurb: 'A few clues handed back so there are always three things to do.' },
  { id: 'roomy', name: 'Roomy', blurb: 'More handed back: six things to do at every step.' },
];

interface NewGameProps {
  kind: Kind;
  /** A puzzle named in the address, made at once. */
  demo?: Demo | null;
  canCancel: boolean;
  onMade: (puzzle: Puzzle) => void;
  onCancel: () => void;
}

export function NewGame({ kind: initialKind, demo, canCancel, onMade, onCancel }: NewGameProps) {
  const [kind, setKind] = useState<Kind>(demo?.kind ?? initialKind);
  const [chosenLevel, setLevel] = useState<Level>(demo?.level ?? 'beginner');
  // the surface has no inside, so no sub-cubes, so no key-move puzzles
  const level = kind === 'surface' && chosenLevel === 'keymoves' ? 'beginner' : chosenLevel;
  const [breadth, setBreadth] = useState<Breadth>(demo?.breadth ?? 'gentle');
  const [progress, setProgress] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [pasted, setPasted] = useState('');
  const worker = useRef<Worker | null>(null);

  useEffect(() => () => worker.current?.terminate(), []);

  const run = (request: WorkerRequest) => {
    worker.current?.terminate();
    const w = new Worker(new URL('../generate.worker.ts', import.meta.url), { type: 'module' });
    worker.current = w;
    setError(null);
    setProgress(0);
    w.onmessage = (event: MessageEvent<WorkerReply>) => {
      const reply = event.data;
      if (reply.type === 'progress') setProgress(reply.done);
      else {
        w.terminate();
        worker.current = null;
        setProgress(null);
        if (reply.type === 'made') onMade(reply.puzzle);
        else setError(reply.message);
      }
    };
    w.onerror = (e) => {
      setProgress(null);
      setError(e.message || 'The worker failed.');
    };
    w.postMessage(request);
  };

  const make = () => run({ type: 'make', kind, level, breadth, seed: Math.floor(Math.random() * 2 ** 31) });
  const busy = progress !== null;

  // Once on arrival — the address is a request, not a setting. The effect owns the worker it starts,
  // so development's mount, unmount and mount again ends with one worker running rather than none.
  useEffect(() => {
    if (!demo) return;
    run({ type: 'make', kind: demo.kind, level: demo.level, breadth: demo.breadth, seed: demo.seed });
    return () => {
      worker.current?.terminate();
      worker.current = null;
    };
  }, [demo]);

  return (
    <div className="new-game" role="dialog" aria-label="New puzzle">
      <h1>
        Sudoku <em>in three dimensions</em>
      </h1>
      <p className="lede">
        Every slice is a Sudoku. Fill the cells, and watch the slices light up where there is something to do — the colour
        says how easy it is to find.
      </p>

      <div className="choice-row kinds">
        {KINDS.map((k) => (
          <button key={k.id} type="button" className={`kind-card ${kind === k.id ? 'on' : ''}`} onClick={() => setKind(k.id)} disabled={busy}>
            <KindGlyph kind={k.id} />
            <strong>{k.name}</strong>
            <span>{k.blurb}</span>
          </button>
        ))}
      </div>

      <div className="choice-group">
        <h2>Level</h2>
        <div className="choice-row">
          {LEVELS.map((l) => (
            <button
              key={l.id}
              type="button"
              className={`choice ${level === l.id ? 'on' : ''}`}
              onClick={() => setLevel(l.id)}
              disabled={busy || (l.cubeOnly && kind !== 'cube')}
            >
              <strong>{l.name}</strong>
              <span>{l.blurb}</span>
            </button>
          ))}
        </div>
      </div>

      <div className="choice-group">
        <h2>Room to move</h2>
        <div className="choice-row">
          {BREADTHS.map((b) => (
            <button
              key={b.id}
              type="button"
              className={`choice ${breadth === b.id && level !== 'keymoves' ? 'on' : ''}`}
              onClick={() => setBreadth(b.id)}
              disabled={busy || level === 'keymoves'}
              title={level === 'keymoves' ? 'A key-move cube is made for its stalls, so there is no room to hand back' : undefined}
            >
              <strong>{b.name}</strong>
              <span>{b.blurb}</span>
            </button>
          ))}
        </div>
      </div>

      <div className="make-row">
        <button type="button" className="primary" onClick={make} disabled={busy}>
          {busy ? (level === 'keymoves' ? 'Digging and playing it through…' : 'Digging…') : 'Make the puzzle'}
        </button>
        {canCancel && (
          <button type="button" onClick={onCancel} disabled={busy}>
            Back to the game
          </button>
        )}
        {busy && (
          <div className="progress" role="progressbar" aria-valuenow={Math.round(progress * 100)} aria-valuemin={0} aria-valuemax={100}>
            <div style={{ width: `${Math.round(progress * 100)}%` }} />
          </div>
        )}
      </div>
      {error && <p className="error">{error}</p>}

      <details className="paste">
        <summary>Paste a puzzle from the experiment</summary>
        <p>
          A value string as <code>tools/cube-experiment</code>’s <code>dig</code> prints it: {kind === 'cube' ? 729 : 386} characters, cells in{' '}
          <code>x-y-z</code> order, <code>.</code> for empty. It is checked for exactly one solution first.
        </p>
        <textarea value={pasted} onChange={(e) => setPasted(e.target.value)} rows={4} spellCheck={false} />
        <button type="button" onClick={() => run({ type: 'paste', kind, text: pasted })} disabled={busy || !pasted.trim()}>
          Play this {kind}
        </button>
      </details>
    </div>
  );
}

function KindGlyph({ kind }: { kind: Kind }) {
  // An isometric box with each face split into its 3x3 boxes; the cube also shows the slices that
  // run through its inside, as dots where they cross.
  const faces: [number, number, number, number, number, number, string][] = [
    [10, 28, 40, 20, 40, -20, 'g-top'],
    [10, 28, 40, 20, 0, 44, 'g-left'],
    [50, 48, 40, -20, 0, 44, 'g-right'],
  ];
  const lines: string[] = [];
  for (const [ox, oy, ux, uy, vx, vy] of faces) {
    for (const t of [1 / 3, 2 / 3]) {
      lines.push(`M${ox + ux * t} ${oy + uy * t} L${ox + ux * t + vx} ${oy + uy * t + vy}`);
      lines.push(`M${ox + vx * t} ${oy + vy * t} L${ox + vx * t + ux} ${oy + vy * t + uy}`);
    }
  }
  return (
    <svg viewBox="0 0 100 100" className="kind-glyph" aria-hidden="true">
      {faces.map(([ox, oy, ux, uy, vx, vy, cls]) => (
        <path key={cls} className={cls} d={`M${ox} ${oy} l${ux} ${uy} l${vx} ${vy} l${-ux} ${-uy} Z`} />
      ))}
      <path className="g-lines" d={lines.join(' ')} />
      {kind === 'cube' &&
        [1, 2].flatMap((i) =>
          [1, 2].map((j) => <circle key={`${i}${j}`} className="g-core" cx={30 + 13 * i - 13 * j + 7} cy={44 + 7 * i + 7 * j} r={2.2} />),
        )}
    </svg>
  );
}
