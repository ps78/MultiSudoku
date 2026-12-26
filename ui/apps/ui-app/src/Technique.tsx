import { api, navigate, useAsync, type ColorMode, type EvidenceRole } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { ColorToggle } from './ColorMode';
import { ExampleViewer } from './ExampleViewer';

interface TechniqueProps {
  slug: string;
  playerName: string;
  /** Colour mode, owned by the app so that the board and these examples always agree. */
  colors: ColorMode;
}

/** The roles a reader actually meets, in the order they make sense in. */
const LEGEND: { role: EvidenceRole; label: string; what: string }[] = [
  { role: 'Pattern', label: 'Pattern', what: 'the cells the technique is about' },
  { role: 'SetA', label: 'Set A', what: 'one side of a two-sided argument' },
  { role: 'SetB', label: 'Set B', what: 'the other side' },
  { role: 'Pivot', label: 'Pivot', what: 'the cell the argument turns on' },
  { role: 'Pincer', label: 'Pincer', what: 'the cells that do the eliminating' },
  { role: 'Fin', label: 'Fin', what: 'a candidate that spoils the pattern and is dealt with anyway' },
  { role: 'Extra', label: 'Extra', what: 'a candidate the pattern carries over and above its own' },
  { role: 'Witness', label: 'Witness', what: 'supporting evidence, usually "it fits nowhere else"' },
  { role: 'Target', label: 'Target', what: 'a candidate that goes' },
  { role: 'Placed', label: 'Placed', what: 'a value that goes in' },
];

/**
 * One technique: what it is, why it works, and two to four worked examples.
 *
 * The prose comes first and the examples after, but the examples are the point — the prose is
 * there for the reader who wants the argument stated once in words before watching it happen.
 */
export function Technique({ slug, playerName, colors }: TechniqueProps) {
  const detail = useAsync(() => api.getTechnique(slug), [slug]);

  const technique = detail.data?.technique;
  const examples = detail.data?.examples ?? [];

  return (
    <div className="app learn">
      <AppBar
        title={technique?.name ?? slug}
        back="learn"
        backLabel="Every technique"
        playerName={playerName}
      >
        {/* Wherever there is a board to draw. Every shape in the catalogue has few enough symbols
            to colour, and an example on one that did not would be drawn in glyphs by the renderer
            regardless, so this does not ask each example's shape first. */}
        {examples.length > 0 && <ColorToggle colors={colors} />}
      </AppBar>

      <div className="scroll">
        {detail.loading && <p className="muted pad-in">Loading…</p>}
        {detail.error && <p className="banner error">{detail.error}</p>}

        {technique && (
          <>
            <div className="chips">
              <span className="tag">{technique.level}</span>
              <span className="tag" title="Difficulty score, from HoDoKu's published table">
                score {technique.priority}
              </span>
              <span className="tag">
                {technique.type === 'Cell' ? 'places a value' : 'removes candidates'}
              </span>
              {technique.requiresUniqueSolution && (
                <span
                  className="tag warn"
                  title="Argues from the puzzle having exactly one solution. Unsound on a puzzle that does not."
                >
                  needs a unique solution
                </span>
              )}
            </div>

            <article className="prose">
              {technique.description
                .split(/\n\s*\n/)
                .map((paragraph) => paragraph.trim())
                .filter(Boolean)
                .map((paragraph, index) => (
                  <p key={index}>{emphasise(paragraph)}</p>
                ))}
            </article>

            {/* After the prose rather than after the examples: the page is long, and the reader
                most likely to want this is the one who has just read the argument and wants to
                try it rather than watch it four more times. */}
            {technique.practiceCount > 0 && (
              <p className="pad-in">
                <button className="primary" onClick={() => navigate(`practice/${technique.slug}`)}>
                  Practise it — {technique.practiceCount} boards
                </button>
              </p>
            )}

            {technique.referenceUrl && (
              <p className="muted pad-in">
                Another account of it:{' '}
                <a href={technique.referenceUrl} target="_blank" rel="noreferrer noopener">
                  {new URL(technique.referenceUrl).hostname.replace(/^www\./, '')}
                </a>
              </p>
            )}

            <h2>Examples</h2>

            {examples.length === 0 && (
              <p className="banner">
                No worked example ships for this technique yet. Run{' '}
                <code>multisudoku mine-examples</code> to generate them.
              </p>
            )}

            {examples.map((example, index) => (
              <ExampleViewer
                key={example.id}
                example={example}
                label={`Example ${index + 1} of ${examples.length}`}
                colorMode={colors.on}
              />
            ))}

            {examples.length > 0 && (
              <details className="legend">
                <summary>What the colours mean</summary>
                <p className="muted">
                  The same vocabulary is used on every technique, so it is worth learning once.
                </p>
                <ul>
                  {LEGEND.map((entry) => (
                    <li key={entry.role}>
                      <span
                        className="swatch"
                        style={{
                          background: `var(--role-${kebab(entry.role)}-wash)`,
                          borderColor: `var(--role-${kebab(entry.role)})`,
                          color: `var(--role-${kebab(entry.role)})`,
                        }}
                      >
                        {entry.label}
                      </span>
                      <span className="muted">{entry.what}</span>
                    </li>
                  ))}
                  <li>
                    <span className="swatch link-swatch">— — —</span>
                    <span className="muted">
                      a solid line is a strong link (exactly one of the two is true), a dashed one
                      is weak (at most one)
                    </span>
                  </li>
                </ul>
              </details>
            )}
          </>
        )}
      </div>
    </div>
  );
}

/** `SetA` becomes `set-a`, matching the css custom property names. */
function kebab(role: EvidenceRole): string {
  return role.replace(/([a-z0-9])([A-Z])/g, '$1-$2').toLowerCase();
}

/**
 * Renders `*emphasis*` in the technique prose.
 *
 * The descriptions lean on emphasis to carry the argument — "the corners must carry the *same*
 * single extra", "x can be in at most one of the two sets" — and dropping it costs the reader the
 * word the sentence turns on. This is the whole of the markdown the prose is allowed to use;
 * anything more would want a real renderer, and nothing needs one.
 */
function emphasise(text: string) {
  return text
    .split(/\*([^*]+)\*/g)
    .map((part, index) => (index % 2 === 1 ? <em key={index}>{part}</em> : part));
}
