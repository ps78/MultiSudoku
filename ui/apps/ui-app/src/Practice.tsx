import { api, navigate, useAsync, type StrategyLevel, type Technique } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { doneCount, spottedCount, type PracticeProgress } from './practiceProgress';
import type { KnownTechniques } from './preferences';
import { Tile } from './Tile';

interface PracticeProps {
  playerName: string;
  progress: PracticeProgress;
  known: KnownTechniques;
}

const LEVELS: StrategyLevel[] = ['Beginner', 'Intermediate', 'Advanced', 'Expert'];

/**
 * The techniques to practise, with how far each has got.
 *
 * Practising is the other half of the Learn pages: those show a technique being found, and this
 * hands over a board where it can be found and leaves the finding to the player. A whole puzzle is
 * the wrong unit for that — the technique turns up once, late, after twenty minutes of singles —
 * so every board here is a position where it applies right now.
 *
 * Grouped by level in the solver's order, like the Learn index and the checklist, because that is
 * the order a technique becomes worth learning in. A technique ticked as known is shown ticked and
 * still offered: knowing one and being quick at spotting it are different things.
 *
 * Two to a row and names only, like the home screen's tiles. How far each has got used to be a
 * sentence under the name; it is a bar now, filling as boards are done, with the sentence kept as
 * the tile's title for whoever wants the numbers.
 */
export function Practice({ playerName, progress, known }: PracticeProps) {
  const techniques = useAsync(() => api.getTechniques(), []);

  const byLevel = new Map<StrategyLevel, Technique[]>();
  for (const technique of techniques.data ?? []) {
    byLevel.set(technique.level, [...(byLevel.get(technique.level) ?? []), technique]);
  }

  return (
    <div className="app learn">
      <AppBar title="Practice" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {techniques.loading && <p className="muted pad-in">Loading…</p>}
        {techniques.error && <p className="banner error">{techniques.error}</p>}

        {LEVELS.map((level) => {
          const list = byLevel.get(level);
          if (!list || list.length === 0) return null;

          return (
            <section key={level} className="level">
              <h2>{level}</h2>
              <ul className="tile-grid">
                {list.map((technique) => {
                  const done = doneCount(progress, technique.slug);
                  const spotted = spottedCount(progress, technique.slug);
                  const empty = technique.practiceCount === 0;

                  return (
                    <li key={technique.slug}>
                      <Tile
                        name={technique.name}
                        ticked={known.names.has(technique.name)}
                        tickTitle="Ticked as a technique you know"
                        disabled={empty}
                        title={
                          empty
                            ? 'No practice boards yet.'
                            : done === 0
                              ? `${technique.practiceCount} boards`
                              : `${done} of ${technique.practiceCount} done, ${spotted} found unaided`
                        }
                        onClick={() => navigate(`practice/${technique.slug}`)}
                      >
                        {/* Only once there is something to show: an empty bar on every tile would
                            be forty lines saying nothing. */}
                        {done > 0 && (
                          <span className="tile-progress" aria-hidden="true">
                            <span style={{ width: `${(100 * done) / technique.practiceCount}%` }} />
                          </span>
                        )}
                      </Tile>
                    </li>
                  );
                })}
              </ul>
            </section>
          );
        })}
      </div>
    </div>
  );
}
