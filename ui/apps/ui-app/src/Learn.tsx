import { api, navigate, useAsync, type StrategyLevel, type Technique } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { Tile } from './Tile';

interface LearnProps {
  playerName: string;
}

/**
 * The technique index: every solving technique the engine knows, easiest first.
 *
 * Grouped by level rather than listed flat, because the level is the one thing a reader wants to
 * navigate by — somebody stuck on a hard puzzle is looking for what to try next, and that is a
 * question about difficulty.
 *
 * Two to a row and names only, like the home screen's tiles. Each used to carry its one-line
 * summary and its difficulty score, which made forty techniques a long scroll of sentences; the
 * summary is the first thing on the technique's own page and the score is beside it there, and
 * within a level the list is already in score order.
 */
export function Learn({ playerName }: LearnProps) {
  const techniques = useAsync(() => api.getTechniques(), []);

  const levels: StrategyLevel[] = ['Beginner', 'Intermediate', 'Advanced', 'Expert'];
  const byLevel = new Map<StrategyLevel, Technique[]>();
  for (const technique of techniques.data ?? []) {
    const list = byLevel.get(technique.level) ?? [];
    list.push(technique);
    byLevel.set(technique.level, list);
  }

  return (
    <div className="app learn">
      <AppBar title="Learn" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {techniques.loading && <p className="muted pad-in">Loading…</p>}
        {techniques.error && <p className="banner error">{techniques.error}</p>}

        {levels.map((level) => {
          const list = byLevel.get(level);
          if (!list || list.length === 0) return null;

          return (
            <section key={level} className="level">
              <h2>{level}</h2>
              <ul className="tile-grid">
                {list.map((technique) => (
                  <li key={technique.slug}>
                    <Tile
                      name={technique.name}
                      title={technique.summary}
                      onClick={() => navigate(`learn/${technique.slug}`)}
                    />
                  </li>
                ))}
              </ul>
            </section>
          );
        })}
      </div>
    </div>
  );
}
