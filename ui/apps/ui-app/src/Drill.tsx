import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  api,
  ApiError,
  navigate,
  SudokuGrid,
  supportsColorMode,
  symbolColors,
  useAsync,
  useGridKeyboard,
  useLayout,
  type ColorMode,
  type DrawableCell,
  type EvidenceRole,
  type Layout,
  type PracticeBoard,
  type PracticeHint,
  type TechniqueFiring,
} from '@multisudoku/shared';
import { BoardZoom } from './BoardZoom';
import { AppBar } from './Chrome';
import { ColorToggle, SymbolLegend, SymbolName } from './ColorMode';
import { nextBoard, spottedCount, SPOTS_TO_KNOW, type PracticeProgressState } from './practiceProgress';
import type { KnownTechniques } from './preferences';
import { playSound } from './sound';
import { buildStages } from './stages';

interface DrillProps {
  slug: string;
  playerName: string;
  practice: PracticeProgressState;
  known: KnownTechniques;
  /** Colour mode, owned by the app so that a puzzle and a practice board always agree. */
  colors: ColorMode;
}

/** What the line under the prompt says about the last thing that happened. */
interface Feedback {
  tone: 'good' | 'bad' | 'info';
  /** Not only a string: a sentence naming a symbol shows its colour when the board does. */
  text: React.ReactNode;
}

/** The three passes an explanation is drawn in; after a board is done, the reader steps through. */
const STAGE_NAMES = ['The shape', 'Why it works', 'What it proves'];

/**
 * One technique's practice boards, a board at a time.
 *
 * Each board is a position where the technique applies as the next move, with the candidates
 * already written in as the player's own marks. The player's move is the technique's move — rub
 * out a candidate it removes, or place the value it gives — and the server judges it, because the
 * answer is not in the browser until the move has been made or the player gives up. A move is a
 * question rather than an edit: a wrong guess leaves the marks as they were, so it costs nothing to
 * take back. A right one rubs the candidate out, and the board is finished once every candidate the
 * pattern removes is gone — a unique rectangle clears two, and clearing one of them is half of it.
 *
 * A found pattern is drawn with the same stages as the technique's own page, so what the player
 * sees on finding one is exactly what the page showed them before they tried.
 *
 * Hints come in three steps, each giving away more: the digit to look at, then the cells of the
 * pattern, then the answer. Any of them makes the board count as found with help rather than
 * unaided, which is what decides whether the app later offers to count the technique as known.
 */
export function Drill({ slug, playerName, practice, known, colors }: DrillProps) {
  const set = useAsync(() => api.getPractice(slug), [slug]);
  const technique = set.data?.technique;
  const boards = set.data?.boards ?? [];
  const outcomes = practice.progress[slug];

  const [boardId, setBoardId] = useState<string | undefined>(undefined);

  // The first board, once the set has arrived: wherever the player left off.
  useEffect(() => {
    if (boardId === undefined && boards.length > 0)
      setBoardId(nextBoard(boards.map((b) => b.id), outcomes));
  }, [boardId, boards, outcomes]);

  const board = boards.find((b) => b.id === boardId);
  const index = board ? boards.indexOf(board) : -1;

  // Up here rather than in the board, because the bar needs it too: the colour switch is offered
  // only on a shape with few enough symbols to tell apart, exactly as it is over a puzzle. Every
  // board of a set is the same shape in practice, so moving to the next one does not reload it.
  const layout = useLayout(board?.geometryId ?? null);
  const colorable = supportsColorMode(layout.data?.geometry.symbols ?? []);

  return (
    <div className="app game drill">
      <AppBar
        title={technique?.name ?? slug}
        back="practice"
        backLabel="Every technique"
        playerName={playerName}
      >
        {colorable && <ColorToggle colors={colors} />}
      </AppBar>

      {set.loading && <p className="muted pad-in">Loading…</p>}
      {set.error && <p className="banner error">{set.error}</p>}
      {set.data && boards.length === 0 && (
        <p className="banner">No practice boards ship for this technique yet.</p>
      )}

      {layout.error && <p className="banner error">{layout.error}</p>}

      {technique && board && (
        // keyed by board, so that everything about the last board — the selection, the hint, the
        // pattern drawn on it — goes with it rather than having to be reset field by field
        <DrillBoard
          key={board.id}
          slug={slug}
          name={technique.name}
          board={board}
          layout={layout.data}
          colorMode={colors.on && colorable}
          position={`Board ${index + 1} of ${boards.length}`}
          practice={practice}
          known={known}
          onNext={() => setBoardId(nextBoard(boards.map((b) => b.id), outcomes, board.id))}
        />
      )}
    </div>
  );
}

interface DrillBoardProps {
  slug: string;
  name: string;
  board: PracticeBoard;
  /** The board's shape, once it has arrived. */
  layout: Layout | null;
  colorMode: boolean;
  position: string;
  practice: PracticeProgressState;
  known: KnownTechniques;
  onNext: () => void;
}

function DrillBoard({
  slug,
  name,
  board,
  layout,
  colorMode,
  position,
  practice,
  known,
  onNext,
}: DrillBoardProps) {
  const symbols = useMemo(() => layout?.geometry.symbols ?? [], [layout]);
  const padColors = useMemo(() => (colorMode ? symbolColors(symbols) : null), [colorMode, symbols]);

  /** A symbol as a sentence names it: with its colour in front when the board is in colours. */
  const said = useCallback(
    (symbol: string) => <SymbolName symbol={symbol} symbols={symbols} on={colorMode} />,
    [colorMode, symbols],
  );

  const original = useMemo(() => {
    const map = new Map<number, string[]>();
    for (const cell of board.cells) map.set(cell.id, cell.candidates);
    return map;
  }, [board]);

  // Every value on a practice board was there before the player arrived, so every one is drawn as
  // a clue. Drawn as entered they share the marks' colour, and the board reads as one blue haze.
  const givens = useMemo(() => {
    const set = new Set<number>();
    for (let id = 0; id < board.values.length; id++) if (board.values[id] !== '0') set.add(id);
    return set;
  }, [board]);

  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [feedback, setFeedback] = useState<Feedback | null>(null);
  const [busy, setBusy] = useState(false);

  const [hint, setHint] = useState<PracticeHint | null>(null);
  const [hintStep, setHintStep] = useState(0);

  // The patterns the player's moves belong to, and the candidates they have rightly rubbed out.
  // Finding the technique is the first right move; the board is finished once every candidate of
  // one of those patterns is gone, because a technique that clears two candidates has not been
  // carried out by clearing one of them.
  const [spotted, setSpotted] = useState<TechniqueFiring[]>([]);
  const [rubbed, setRubbed] = useState<ReadonlySet<string>>(() => new Set());

  // the patterns, once the board is finished — by carrying one out, or by giving up
  const [found, setFound] = useState<TechniqueFiring[] | null>(null);
  const [foundBy, setFoundBy] = useState<'spotted' | 'helped' | 'shown' | null>(null);
  const [shown, setShown] = useState(0);
  const [stage, setStage] = useState(2);

  const done = found !== null;
  const helped = hintStep > 0;

  // What the player has left: the candidates they were handed, less the ones they rubbed out.
  // Once the board is done the explanation takes over, and it is drawn on the position as it was
  // handed over, so that "what it proves" has the candidates it removes to point at.
  const marks = useMemo(() => {
    if (done || rubbed.size === 0) return original;
    const map = new Map<number, string[]>();
    for (const [id, candidates] of original)
      map.set(id, candidates.filter((symbol) => !rubbed.has(markKey(id, symbol))));
    return map;
  }, [done, original, rubbed]);

  const fail = (err: unknown) =>
    setFeedback({ tone: 'bad', text: err instanceof ApiError ? err.message : String(err) });

  const move = useCallback(
    async (symbol: string) => {
      if (done || busy || selectedId === null || board.values[selectedId] !== '0') return;

      if (!board.places && !marks.get(selectedId)?.includes(symbol)) {
        playSound('click');
        setFeedback({ tone: 'info', text: <>{said(symbol)} is not a candidate there.</> });
        return;
      }

      setBusy(true);
      try {
        const verdict = await api.checkPractice(slug, board.id, {
          cellId: selectedId,
          symbol,
          kind: board.places ? 'place' : 'eliminate',
        });

        if (verdict.verdict === 'Spotted') {
          // the find is what is recorded, and it is recorded once: what comes after it is finishing
          if (foundBy === null) {
            const outcome = helped ? 'helped' : 'spotted';
            practice.record(slug, board.id, outcome);
            setFoundBy(outcome);
          }

          const patterns = union(spotted, verdict.firings);
          const cleared = board.places ? rubbed : new Set(rubbed).add(markKey(selectedId, symbol));
          const finished = board.places
            ? patterns
            : patterns.filter((f) => remaining(f, cleared) === 0);

          setSpotted(patterns);
          setRubbed(cleared);

          // A move is heard once its verdict is in, because until then it is a question and not an
          // edit: the candidate rubbed out, or — when that was the last one the pattern removes, or
          // the value it gives — the chime of a board finished.
          if (finished.length > 0) {
            playSound('success');
            setFound(finished);
            setFeedback(null);
          } else {
            playSound('markOff');
            const left = Math.min(...patterns.map((f) => remaining(f, cleared)));
            setFeedback({
              tone: 'good',
              text: `It removes ${left} more ${left === 1 ? 'candidate' : 'candidates'} here. Rub ${left === 1 ? 'it' : 'them'} out too.`,
            });
          }
        } else if (verdict.verdict === 'NotThis') {
          // not wrong, only not what was asked for: no verdict in the sound either
          playSound('click');
          setFeedback({
            tone: 'info',
            text: board.places
              ? <>{said(symbol)} does go there, but it isn't the {name} that says so.</>
              : `That isn't one the ${name} removes here.`,
          });
        } else {
          playSound('fail');
          setFeedback({
            tone: 'bad',
            text: board.places
              ? <>{said(symbol)} is not the answer for that cell.</>
              : <>{said(symbol)} is that cell's answer, so it has to stay.</>,
          });
        }
      } catch (err) {
        fail(err);
      } finally {
        setBusy(false);
      }
    },
    [board, busy, done, foundBy, helped, marks, name, practice, rubbed, said, selectedId, slug, spotted],
  );

  const askHint = async () => {
    if (done || busy) return;
    setBusy(true);
    try {
      if (hintStep < 2) {
        const help = hint ?? (await api.getPracticeHint(slug, board.id));
        setHint(help);
        // a pattern that is not about particular digits has nothing to say at the first step
        setHintStep(hintStep === 0 && help.symbols.length > 0 ? 1 : 2);
        setFeedback(null);
      } else {
        const answer = await api.getPracticeAnswer(slug, board.id);
        practice.record(slug, board.id, 'shown');
        setFound(answer);
        setFoundBy('shown');
        setFeedback(null);
      }
    } catch (err) {
      fail(err);
    } finally {
      setBusy(false);
    }
  };

  /** Found, but not every candidate rubbed out yet, and the player would rather see the rest. */
  const showRest = () => {
    if (spotted.length === 0) return;
    setFound(spotted);
    setFeedback(null);
  };

  useGridKeyboard({
    layout,
    selectedId,
    onSelect: setSelectedId,
    onPlace: (symbol) => void move(symbol),
    onToggleMark: (symbol) => void move(symbol),
    enabled: !done,
  });

  const onSelect = useCallback((cell: DrawableCell) => setSelectedId(cell.id), []);

  // What is drawn over the board: the finished pattern at the chosen stage; while finishing one,
  // its shape and nothing it proves; else the hint's shape.
  const firing = found?.[Math.min(shown, found.length - 1)];
  const finishing = !done && spotted.length > 0 ? spotted[0] : undefined;
  const drawing = useMemo(() => {
    const pattern = firing ?? finishing;
    if (pattern) {
      const stages = buildStages({
        values: board.values,
        annotations: pattern.annotations,
        eliminations: pattern.eliminations,
        placements: pattern.placements,
        note: pattern.note,
      });

      if (firing) return stages[Math.min(stage, stages.length - 1)] ?? null;

      // undimmed: the candidates still to rub out are usually outside the shape
      const shape = stages[0];
      return shape ? { ...shape, dimmed: new Set<number>() } : null;
    }

    if (hint && hintStep >= 2) {
      const cellRoles = new Map<number, EvidenceRole>();
      for (const note of hint.shape.cells) cellRoles.set(note.cellId, note.role);

      const candidateRoles = new Map<number, Map<string, EvidenceRole>>();
      for (const note of hint.shape.candidates) {
        const inner = candidateRoles.get(note.cellId) ?? new Map<string, EvidenceRole>();
        inner.set(note.symbol, note.role);
        candidateRoles.set(note.cellId, inner);
      }

      return { cellRoles, candidateRoles, bands: [], links: [], dimmed: new Set<number>() };
    }

    return null;
  }, [board.values, finishing, firing, hint, hintStep, stage]);

  // Once a board is done the stages take over the line; the placed values go in so that a
  // technique that places one is seen to.
  const values = useMemo(() => {
    if (!firing || firing.placements.length === 0) return board.values;
    const chars = board.values.split('');
    for (const change of firing.placements) chars[change.cellId] = change.symbols[0] ?? '0';
    return chars.join('');
  }, [board.values, firing]);

  const spottedTimes = spottedCount(practice.progress, slug);
  const offerKnown = done && foundBy === 'spotted' && spottedTimes >= SPOTS_TO_KNOW && !known.names.has(name);

  const prompt = board.places
    ? `There is ${withArticle(name)} here. Place the value it gives.`
    : `There is ${withArticle(name)} here. Rub out a candidate it removes.`;

  const hintText =
    hintStep === 1 && hint
      ? hint.symbols.length === 1
        ? <>Look at the {said(hint.symbols[0] ?? '')}s.</>
        : (
            <>
              Look at the candidates{' '}
              {hint.symbols.map((symbol, i) => (
                <span key={symbol}>
                  {i > 0 && ', '}
                  {said(symbol)}
                </span>
              ))}
              .
            </>
          )
      : hintStep === 2
        ? 'The highlighted cells make the pattern.'
        : null;

  // The answer to the right move, said where the question was and in its colours. A small tag in
  // the corner was all it used to get, and beside a cell washed red it read as the wrong answer.
  const headline =
    foundBy === 'shown'
      ? `Here is the ${name}.`
      : foundBy === null
        ? null
        : `✓ That's the ${name}${foundBy === 'helped' ? ', found with a hint' : ''}.`;

  return (
    <>
      <div className="statusline">
        <span className="statusmsg">{position}</span>
        {done && foundBy === 'spotted' && <span className="tag good">found unaided</span>}
        {done && foundBy === 'helped' && <span className="tag">found with a hint</span>}
        {foundBy === 'shown' && <span className="tag warn">shown</span>}
      </div>

      {headline ? (
        <section className={foundBy === 'shown' ? 'drill-prompt drill-found shown' : 'drill-prompt drill-found'}>
          <p className="drill-headline">{headline}</p>
          <p className={feedback && !done ? `drill-detail ${feedback.tone}` : 'drill-detail'}>
            {done ? (firing?.note ?? '') : (feedback?.text ?? '')}
          </p>
        </section>
      ) : (
        <section className="drill-prompt">
          <p className="drill-ask">{prompt}</p>
          <p className={feedback ? `drill-feedback ${feedback.tone}` : 'drill-feedback muted'}>
            {feedback?.text ?? hintText ?? (board.places ? 'Pick a cell, then a value.' : 'Pick a cell, then the candidate to rub out.')}
          </p>
        </section>
      )}

      <main className="board">
        {!layout && <p className="muted">Loading…</p>}
        {layout && (
          <BoardZoom resetOn={board.id}>
            <SudokuGrid
              layout={layout}
              values={values}
              givens={givens}
              marks={marks}
              selectedId={done ? null : selectedId}
              cellRoles={drawing?.cellRoles}
              candidateRoles={drawing?.candidateRoles}
              bands={drawing?.bands}
              links={drawing?.links}
              dimmed={drawing?.dimmed}
              colorMode={colorMode}
              onSelect={done ? undefined : onSelect}
            />
          </BoardZoom>
        )}
      </main>

      {done ? (
        <>
          {/* The pad was the legend, and it has gone; the note above still names symbols. */}
          <SymbolLegend symbols={symbols} on={colorMode} />

          <div className="drill-stages" role="tablist">
            {STAGE_NAMES.map((title, index) => (
              <button
                key={title}
                role="tab"
                aria-selected={stage === index}
                className={stage === index ? 'active' : undefined}
                onClick={() => setStage(index)}
              >
                {title}
              </button>
            ))}
            {found.length > 1 && (
              <button onClick={() => setShown((s) => (s + 1) % found.length)}>
                Pattern {Math.min(shown, found.length - 1) + 1} of {found.length}
              </button>
            )}
          </div>

          {offerKnown && (
            <div className="drill-offer">
              <span>
                You have found the {name} on your own {spottedTimes} times. Count it as a technique you
                know?
              </span>
              <button className="primary" onClick={() => known.set(name, true)}>
                Yes, I know it
              </button>
            </div>
          )}

          <footer className="bar actions">
            <button onClick={() => navigate(`learn/${slug}`)}>How it works</button>
            <button className="primary" onClick={onNext}>
              Next board
            </button>
          </footer>
        </>
      ) : (
        <>
          <div className="pad">
            {symbols.map((symbol) => {
              const usable =
                selectedId !== null &&
                board.values[selectedId] === '0' &&
                (board.places || (marks.get(selectedId)?.includes(symbol) ?? false));

              // the board's pad key, swatch and all, so the pad is the legend here as it is there
              const color = padColors?.get(symbol);

              return (
                <button
                  key={symbol}
                  className={color ? 'padkey coloured' : 'padkey'}
                  disabled={!usable || busy}
                  // the move's verdict is its sound, played once the server has given it
                  data-sound="none"
                  onClick={() => void move(symbol)}
                >
                  {color && <span className="padswatch" style={{ background: color }} />}
                  <span className="padlabel">{symbol}</span>
                </button>
              );
            })}
          </div>

          <footer className="bar actions">
            {spotted.length > 0 ? (
              <button onClick={showRest} disabled={busy}>
                Show the rest
              </button>
            ) : (
              <button onClick={() => void askHint()} disabled={busy}>
                {hintStep === 0 ? 'Hint' : hintStep === 1 ? 'More help' : 'Show me'}
              </button>
            )}
            <button onClick={onNext} title="Leave this board for later">
              Skip
            </button>
          </footer>
        </>
      )}
    </>
  );
}

/** One candidate in one cell, as a set key. */
function markKey(cellId: number, symbol: string): string {
  return `${cellId}:${symbol}`;
}

/** How many of a pattern's eliminations are still on the board. */
function remaining(firing: TechniqueFiring, rubbed: ReadonlySet<string>): number {
  let left = 0;
  for (const change of firing.eliminations)
    for (const symbol of change.symbols) if (!rubbed.has(markKey(change.cellId, symbol))) left++;
  return left;
}

/** The patterns found so far and the ones a new move belongs to, each once. */
function union(known: TechniqueFiring[], more: TechniqueFiring[]): TechniqueFiring[] {
  const seen = new Set(known.map((f) => JSON.stringify(f)));
  return [...known, ...more.filter((f) => !seen.has(JSON.stringify(f)))];
}

/**
 * "an X-Wing", "a Swordfish". By the sound rather than the letter, which for this catalogue means
 * the names read as letters — X, ALS — take "an" and "Unique" does not.
 */
export function withArticle(name: string): string {
  return /^([AEIOX]|ALS)/i.test(name) ? `an ${name}` : `a ${name}`;
}
