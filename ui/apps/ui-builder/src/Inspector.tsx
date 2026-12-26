import { countFilled } from '@multisudoku/shared';
import type {
  AnalysisResult,
  BuildResult,
  Rating as StoredRating,
  SolveResult,
  SolveStep,
} from '@multisudoku/shared';

/**
 * What each measured number means, in the words a tooltip has room for.
 *
 * Kept in one place because the same numbers are shown twice — once for a rating just measured and
 * once for one read back from the store — and two copies of an explanation drift apart.
 */
const TOOLTIPS = {
  guesses:
    'How often the solver ran out of technique and had to try a value to see whether it held. A rated puzzle should need none; any at all means the catalogue could not finish it on deduction alone.',
  deductions:
    'How many times a technique fired. This is the unit the scores are counted in — every score below is a sum or an average over these.',
  cellsChanged:
    'How many cells the solve touched: a value placed, or candidates struck off. One deduction usually changes several cells, so this runs ahead of the deductions.',
  hardestScore:
    "Score of the hardest technique the solve needed, on the catalogue's scale: 4 for a full house, 14 for a hidden single, 500 for a contradiction chain. The solve's worst moment, not its length — total score is the length.",
  totalScore:
    'The scores of every deduction added up: how much work the whole solve was. It grows with the board, so it compares two puzzles of the same geometry and not a 9x9 against a cross.',
  effort:
    'Total score divided by the deductions — what an average move in this solve cost. Size-independent, so a 9x9 and a 5-cross compare, and it is what tells a long grind apart from a genuinely easy puzzle with the same hardest technique.',
  techniques: 'How many different techniques the solve called on.',
  drySpell:
    'The longest run of deductions in a row that placed no value — the stretch where a solver is only striking off candidates and the grid appears not to move.',
  cellsLeft:
    'How much of the grid was still empty when the catalogue ran out. This is what orders unfinished attempts against each other; the total score cannot, because it only counts the deductions that happened.',
  waysForward:
    'Deductions available per position over the opening. Ten ways forward is easier than one of the same difficulty.',
} as const;

interface InspectorProps {
  solveResult: SolveResult | null;
  analysis: AnalysisResult | null;
  /**
   * The rating the open puzzle came out of the store with, if any. Shown when nothing has been
   * measured in this session, so that opening a rated puzzle reports what it cost instead of
   * asking for a solve whose answer is already written down.
   */
  storedRating: StoredRating | null;
  /** What the last Build produced, if anything. */
  buildResult: BuildResult | null;
  /** Whether the rating was written against a stored puzzle, or only measured. */
  ratingSaved: boolean;
  activeStep: SolveStep | null;
  onSelectStep: (step: SolveStep | null) => void;
  /** Null when the board is read-only, which is when there is nothing to put a solution onto. */
  onApplySolution: (() => void) | null;
}

/**
 * Results panel: what the brute-force solver found, how the human solver got through the puzzle,
 * and what Build had to add. Selecting a step highlights the cells it touched on the grid, which is
 * the point of keeping the whole path rather than just the final state.
 */
export function Inspector({
  solveResult,
  analysis,
  storedRating,
  buildResult,
  ratingSaved,
  activeStep,
  onSelectStep,
  onApplySolution,
}: InspectorProps) {
  if (buildResult) {
    return (
      <section>
        <h2>Build</h2>
        {buildResult.addedClues === 0 ? (
          <p className="good">Already exactly one solution — nothing needed adding.</p>
        ) : (
          <p className="good">
            Added {buildResult.addedClues} {buildResult.addedClues === 1 ? 'clue' : 'clues'}; the
            puzzle now has exactly one solution.
          </p>
        )}
        <dl className="facts">
          <dt>Time</dt>
          <dd>{(buildResult.elapsedMs / 1000).toFixed(2)} s</dd>
        </dl>
        <p className="muted small">
          The clues changed, so this is a different puzzle from the one that was open. Save it to
          keep it, and <strong>Check</strong> to rate it.
        </p>
      </section>
    );
  }

  if (solveResult) {
    const verdict =
      solveResult.solutionCount === 0
        ? 'No solution — the puzzle is contradictory'
        : solveResult.solutionCount === 1
          ? 'Exactly one solution — this is a proper puzzle'
          : 'More than one solution — uniqueness techniques are unsound here';

    return (
      <section>
        <h2>Check</h2>
        <p className={solveResult.solutionCount === 1 ? 'good' : 'warn'}>{verdict}</p>
        <dl className="facts">
          <dt>Iterations</dt>
          <dd>{solveResult.iterations}</dd>
          <dt>Time</dt>
          <dd>{solveResult.elapsedMs.toFixed(1)} ms</dd>
          <dt>State</dt>
          <dd>{solveResult.state}</dd>
        </dl>
        {solveResult.solutionCount > 0 && onApplySolution && (
          <button onClick={onApplySolution}>Put the solution on the board</button>
        )}

        {/* A rating of a grid that is not a proper puzzle would be unfounded: the human solver
            leans on techniques that assume one answer exists. So it is not offered at all, rather
            than offered and quietly disbelieved. */}
        {solveResult.solutionCount !== 1 && (
          <p className="muted small">
            Not rated — a difficulty only means something for a puzzle with exactly one solution.
            {solveResult.solutionCount > 1 && ' Build will tighten it to one.'}
          </p>
        )}

        {analysis && (
          <>
            <Rating analysis={analysis} ratingSaved={ratingSaved} />
            <Path analysis={analysis} activeStep={activeStep} onSelectStep={onSelectStep} />
          </>
        )}
      </section>
    );
  }

  if (analysis) {
    return (
      <section>
        <Rating analysis={analysis} ratingSaved={ratingSaved} />
        <Path analysis={analysis} activeStep={activeStep} onSelectStep={onSelectStep} />
      </section>
    );
  }

  if (storedRating) {
    return (
      <section>
        <h2>Inspect</h2>
        <StoredRatingPanel rating={storedRating} />
      </section>
    );
  }

  return (
    <section>
      <h2>Inspect</h2>
      <p className="muted">
        Open a puzzle from the library, or press <strong>New</strong> to lay one out. Then{' '}
        <strong>Check</strong> counts its solutions and, if there is exactly one, rates it.
      </p>
      <p className="muted small">
        <strong>Build</strong> adds clues to a puzzle with several solutions until it has exactly
        one. To say where those clues should go first, press <kbd>Space</kbd> on an empty cell — or
        turn on <strong>Mark</strong> and click, which is easier for a whole region.
      </p>
      <p className="muted small">
        Building an empty figure up from nothing has no bound on it — the generator places a clue,
        counts the solutions and starts again wherever that led nowhere — so it runs on the server
        and the button says <strong>Stop</strong> while it does. Stopping leaves the board exactly
        as it was.
      </p>
      <p className="muted small">
        Rating a cross puzzle can take up to half a minute; it runs as a background job on the
        server, so the UI stays responsive. A draft measured this way keeps its rating when you
        <strong> Save</strong> it — the measurement is held until the puzzle has an id to attach it
        to, rather than the solve being run a second time.
      </p>
    </section>
  );
}

/**
 * The rating a puzzle arrived with, read back from the store rather than measured again.
 *
 * Everything here was written down when the solve happened, so opening a puzzle shows what it cost
 * straight away — the scores, the effort, and which techniques it took. The one thing not stored is
 * the path: it is a list of every changed cell, it is only useful next to the board it was measured
 * on, and keeping one per puzzle would dwarf the puzzles. Press Check for that.
 */
function StoredRatingPanel({ rating }: { rating: StoredRating }) {
  const m = rating.metrics;

  return (
    <>
      <h3>{rating.solved ? 'Rating' : 'Attempt'}</h3>
      <p className={rating.solved ? 'good' : 'warn'}>
        {rating.solved
          ? `${rating.label} — hardest technique ${rating.maxLevel}`
          : 'machine — the technique catalogue ran out before the puzzle did'}
      </p>
      {!rating.solved && (
        <p className="warn small">
          {m?.cellsLeft === undefined
            ? 'The numbers below are what that attempt cost before it stopped, not what the puzzle costs: the solve never finished, so there is nothing here to add up.'
            : `It stopped with ${m.cellsLeft} cells still empty. The numbers below are what that attempt cost before it stopped, not what the puzzle costs: the solve never finished, so there is nothing here to add up.`}
        </p>
      )}
      <p className="muted small">
        {rating.current
          ? 'Measured by the current technique catalogue and kept with the puzzle.'
          : 'Measured against an older technique catalogue, so it may no longer hold. Check re-measures it.'}
        {rating.ratedAt && ` Rated ${new Date(rating.ratedAt).toLocaleString()}.`}
      </p>

      <dl className="facts">
        <dt title={TOOLTIPS.guesses}>Guesses</dt>
        <dd>{rating.backtrackCount}</dd>
        <dt title={TOOLTIPS.cellsChanged}>Cells changed</dt>
        <dd>{rating.stepCount}</dd>
        {m && (
          <>
            <dt title={TOOLTIPS.deductions}>Deductions</dt>
            <dd>{m.deductionCount}</dd>
            <dt title={TOOLTIPS.hardestScore}>Hardest score</dt>
            <dd>{m.maxScore}</dd>
            <dt title={TOOLTIPS.totalScore}>Total score</dt>
            <dd>{m.totalScore}</dd>
            <dt title={TOOLTIPS.effort}>Effort</dt>
            <dd>{m.effort.toFixed(1)}</dd>
            <dt title={TOOLTIPS.techniques}>Techniques</dt>
            <dd>{m.techniqueCount}</dd>
            <dt title={TOOLTIPS.drySpell}>Longest dry spell</dt>
            <dd>{m.longestEliminationRun}</dd>
            {!rating.solved && m.cellsLeft !== undefined && (
              <>
                <dt title={TOOLTIPS.cellsLeft}>Cells left</dt>
                <dd>{m.cellsLeft}</dd>
              </>
            )}
            {m.meanOptions !== undefined && (
              <>
                <dt title={TOOLTIPS.waysForward}>Ways forward</dt>
                <dd>
                  {m.meanOptions.toFixed(2)} avg, {m.minOptions} fewest, {m.forcedStepCount}× forced
                </dd>
              </>
            )}
          </>
        )}
        {rating.elapsedMs !== undefined && (
          <>
            <dt>Time</dt>
            <dd>{(rating.elapsedMs / 1000).toFixed(2)} s</dd>
          </>
        )}
      </dl>

      {!m && (
        <p className="muted small">
          This rating predates the scores, so it carries a level and nothing else. Check measures it
          again.
        </p>
      )}

      {rating.strategyCounts && (
        <>
          <h3>Techniques used</h3>
          <ul className="list">
            {Object.entries(rating.strategyCounts).map(([name, count]) => (
              <li key={name} className="row static">
                <span>{name}</span>
                <span className="muted">{count}×</span>
              </li>
            ))}
          </ul>
        </>
      )}

      <p className="muted small">
        The solve path is not stored — it is one entry per changed cell, and only means anything
        next to the board it was measured on. <strong>Check</strong> re-runs the solve to get it.
      </p>
    </>
  );
}

/** What the human solver made of the puzzle, and whether that was kept. */
function Rating({ analysis, ratingSaved }: { analysis: AnalysisResult; ratingSaved: boolean }) {
  const d = analysis.difficulty;
  const m = d.metrics;

  // Where the solve stopped. The measurement carries it; the board is the fallback for a rating
  // measured before it did, which only a stored one can be.
  const total = analysis.puzzle.values.length;
  const empty = m.cellsLeft ?? total - countFilled(analysis.puzzle.values);

  return (
    <>
      {/* A rating is what a puzzle costs. An abandoned attempt is not that, and calling it one is
          what invites "this puzzle takes a single deduction" — see the note below. */}
      <h3>{d.solved ? 'Rating' : 'Attempt'}</h3>
      <p className={d.solved ? 'good' : 'warn'}>
        {d.solved
          ? `${d.level.toLowerCase()}${d.backtrackCount > 0 ? '+' : ''} — hardest technique ${d.maxLevel}`
          : 'machine — the technique catalogue ran out before the puzzle did'}
      </p>
      {!d.solved && (
        <p className="warn small">
          It stopped with {empty} of {total} cells still empty, because nothing in the catalogue
          applies to the position it reached. The numbers below are what that attempt cost, not what
          the puzzle costs: there is no solve here to add up. <strong>Check</strong>'s solution count
          comes from the brute-force solver, which finishes puzzles no technique can.
        </p>
      )}
      <p className="muted small">
        {ratingSaved
          ? 'Saved against the stored puzzle, so it shows in the library and leaves the rating queue.'
          : 'Measured only. Save the puzzle first if you want the rating kept.'}
      </p>
      <dl className="facts">
        <dt title={TOOLTIPS.guesses}>Guesses</dt>
        <dd>{d.backtrackCount}</dd>
        <dt title={TOOLTIPS.deductions}>Deductions</dt>
        <dd>{m.deductionCount}</dd>
        <dt title={TOOLTIPS.cellsChanged}>Cells changed</dt>
        <dd>{d.stepCount}</dd>
        <dt title={TOOLTIPS.hardestScore}>Hardest score</dt>
        <dd>{m.maxScore}</dd>
        <dt title={TOOLTIPS.totalScore}>Total score</dt>
        <dd>{m.totalScore}</dd>
        <dt title={TOOLTIPS.effort}>Effort</dt>
        <dd>{m.effort.toFixed(1)}</dd>
        <dt title={TOOLTIPS.techniques}>Techniques</dt>
        <dd>{m.techniqueCount}</dd>
        <dt title={TOOLTIPS.drySpell}>Longest dry spell</dt>
        <dd>{m.longestEliminationRun}</dd>
        {!d.solved && (
          <>
            <dt title={TOOLTIPS.cellsLeft}>Cells left</dt>
            <dd>
              {empty} of {total}
            </dd>
          </>
        )}
        {m.meanOptions !== undefined && (
          <>
            <dt title={TOOLTIPS.waysForward}>Ways forward</dt>
            <dd>
              {m.meanOptions.toFixed(2)} avg, {m.minOptions} fewest, {m.forcedStepCount}× forced
            </dd>
          </>
        )}
        <dt>Time</dt>
        <dd>{(analysis.elapsedMs / 1000).toFixed(2)} s</dd>
      </dl>

      <h3>Techniques used</h3>
      <ul className="list">
        {Object.entries(d.strategyCounts).map(([name, count]) => (
          <li key={name} className="row static">
            <span>{name}</span>
            <span className="muted">{count}×</span>
          </li>
        ))}
      </ul>
    </>
  );
}

/** The solve path, one step per deduction. */
function Path({
  analysis,
  activeStep,
  onSelectStep,
}: {
  analysis: AnalysisResult;
  activeStep: SolveStep | null;
  onSelectStep: (step: SolveStep | null) => void;
}) {
  const stalled = !analysis.difficulty.solved;

  return (
    <>
      <h3>{stalled ? 'Path, as far as it got' : 'Path'}</h3>
      <p className="muted small">Select a step to highlight the cells it changed.</p>
      <ol className="steps">
        {analysis.path.map((step) => (
          <li key={step.index}>
            <button
              className={activeStep?.index === step.index ? 'row active' : 'row'}
              onClick={() => onSelectStep(activeStep?.index === step.index ? null : step)}
            >
              <span className="index">{step.index + 1}</span>
              <span>{step.strategy}</span>
              <span className="muted">{step.changes.length}</span>
            </button>
          </li>
        ))}
      </ol>
    </>
  );
}
