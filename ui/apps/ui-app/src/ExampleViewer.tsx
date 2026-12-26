import { useMemo, useState } from 'react';
import { SudokuGrid, useLayout, type TechniqueExample } from '@multisudoku/shared';
import { SymbolLegend } from './ColorMode';
import { buildStages } from './stages';

interface ExampleViewerProps {
  example: TechniqueExample;
  /** Shown above the board, e.g. "Example 2 of 4". */
  label: string;
  /** Draw the symbols as colours, the way the board does when colour mode is on. */
  colorMode?: boolean;
}

/**
 * One worked example, revealed a layer at a time.
 *
 * This is the part that is meant to beat a static diagram. A finished picture of an XY-wing shows
 * a pivot, two pincers, three colours and an arrow, and the reader has to work out which part is
 * the claim and which is the consequence. Here the same picture is built in three passes — the
 * cells the argument is about, then what makes it work, then what it proves — so the order the
 * reader takes it in is the order the argument is made in.
 *
 * The passes are derived from the evidence roles rather than authored per example, so every one of
 * the thirty-eight techniques gets them without anybody writing a script for it.
 */
export function ExampleViewer({ example, label, colorMode = false }: ExampleViewerProps) {
  const layout = useLayout(example.geometryId);
  const [stage, setStage] = useState(0);

  const candidates = useMemo(() => {
    const map = new Map<number, string[]>();
    for (const cell of example.cells)
      if (cell.candidates.length > 0) map.set(cell.id, cell.candidates);
    return map;
  }, [example]);

  const stages = useMemo(() => buildStages(example), [example]);
  const current = stages[Math.min(stage, stages.length - 1)];

  return (
    <section className="example">
      <header className="example-head">
        <span className="example-label">{label}</span>
        <MinimalityTag example={example} />
      </header>

      <div className="example-board">
        {layout.loading && <p className="muted">Loading…</p>}
        {layout.error && <p className="banner error">{layout.error}</p>}
        {layout.data && current && (
          <SudokuGrid
            layout={layout.data}
            values={example.values}
            candidates={candidates}
            cellRoles={current.cellRoles}
            candidateRoles={current.candidateRoles}
            bands={current.bands}
            links={current.links}
            dimmed={current.dimmed}
            colorMode={colorMode}
            showOverlaps={false}
          />
        )}
      </div>

      {/* The steps below name symbols by their characters, and there is no pad on this page to
          say which colour that is. */}
      {layout.data && <SymbolLegend symbols={layout.data.geometry.symbols} on={colorMode} />}

      <ol className="steps">
        {stages.map((entry, index) => (
          <li
            key={entry.title}
            className={index === stage ? 'step current' : index < stage ? 'step done' : 'step'}
          >
            <button onClick={() => setStage(index)}>
              <span className="step-title">{entry.title}</span>
              <span className="step-text">{entry.text}</span>
            </button>
          </li>
        ))}
      </ol>

      <div className="example-nav">
        <button onClick={() => setStage((s) => Math.max(0, s - 1))} disabled={stage === 0}>
          ‹ Back
        </button>
        <span className="muted">
          {stage + 1} / {stages.length}
        </span>
        <button
          onClick={() => setStage((s) => Math.min(stages.length - 1, s + 1))}
          disabled={stage >= stages.length - 1}
        >
          Next ›
        </button>
      </div>
    </section>
  );
}

/** How strong this example's "nothing easier applies" claim is, said plainly. */
function MinimalityTag({ example }: { example: TechniqueExample }) {
  if (example.minimality === 'Minimal') {
    return (
      <span className="tag good" title="Every cheaper technique was tried here and none of them fires.">
        nothing easier applies
      </span>
    );
  }

  const others = example.alsoFires.join(', ');

  if (example.minimality === 'Focused') {
    return (
      <span className="tag" title={`Also fires elsewhere on this board: ${others}`}>
        easier techniques apply elsewhere
      </span>
    );
  }

  return (
    <span className="tag warn" title={`Also reaches these cells: ${others}`}>
      {others || 'an easier technique'} reaches this too
    </span>
  );
}
