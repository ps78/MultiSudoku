import { api, useAsync, type StrategyLevel, type Technique } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import type { KnownTechniques } from './preferences';
import { Tile } from './Tile';

interface TechniquesProps {
  playerName: string;
  known: KnownTechniques;
}

/** The order the solver tries them in, which is the order to read them in. */
const LEVELS: StrategyLevel[] = ['Beginner', 'Intermediate', 'Advanced', 'Expert'];

/**
 * Which techniques the player says they can use.
 *
 * One list, ticked, and nothing is computed from it here — what it is *for* is the mark on the
 * board: a puzzle whose measured solve used nothing outside this set is one this player can
 * finish, and the board says so. Everything this screen has to get right is therefore about the
 * list being honest, because a tick is a promise the board will make on their behalf.
 *
 * Grouped by level and shown in the solver's own order, the same way {@link Learn} shows them. It
 * is the order somebody learns them in, so ticking down the list from the top is the shape the
 * screen should have — and the levels are what most people will tick or untick wholesale, which
 * is what the button beside each heading is for.
 *
 * Deliberately not seeded with anything. An app that started with the beginner techniques already
 * ticked would be telling the player what they know, and the first thing the mark has to be is
 * theirs. Empty means no puzzle is ever marked, which is the honest reading of "I have not said".
 *
 * Two to a row and names only, the same tiles as {@link Learn} and {@link Practice}, so the three
 * lists of one catalogue look like one list. Each used to be a card carrying its one-line summary,
 * which made forty techniques a long scroll of sentences; the summary is kept as the tile's title,
 * and the Learn page is where a name nobody recognises gets explained.
 */
export function Techniques({ playerName, known }: TechniquesProps) {
  const techniques = useAsync(() => api.getTechniques(), []);

  const all = techniques.data ?? [];
  const byLevel = new Map<StrategyLevel, Technique[]>();
  for (const technique of all) {
    byLevel.set(technique.level, [...(byLevel.get(technique.level) ?? []), technique]);
  }

  // Counted over what the catalogue actually holds rather than over the stored set, so a tick left
  // behind by a renamed technique cannot make this read "39 of 38".
  const ticked = all.filter((technique) => known.names.has(technique.name)).length;

  return (
    <div className="app learn">
      <AppBar
        title="Techniques you know"
        back="settings"
        backLabel="Settings"
        playerName={playerName}
      />

      <div className="scroll">
        <p className="lede">
          Tick what you can use. A puzzle the solver finished with nothing outside this list is
          marked <strong>within reach</strong> on the board — so the list is a promise the board
          makes for you, and it is worth leaving a technique unticked until you really have it.
        </p>

        {techniques.loading && <p className="muted pad-in">Loading…</p>}
        {techniques.error && <p className="banner error">{techniques.error}</p>}

        {all.length > 0 && (
          <p className="note">
            {ticked === 0
              ? 'Nothing ticked yet, so no puzzle is marked.'
              : `${ticked} of ${all.length} ticked.`}
          </p>
        )}

        {LEVELS.map((level) => {
          const list = byLevel.get(level);
          if (!list || list.length === 0) return null;

          const names = list.map((technique) => technique.name);
          const every = names.every((name) => known.names.has(name));

          return (
            <section key={level} className="level">
              {/* The whole level in one press. Most people's answer to "do you know the beginner
                  techniques?" is one answer, not eight, and the rows are still there for the
                  levels where it is not. */}
              <h2>
                {level}
                <button className="chip" onClick={() => known.setMany(names, !every)}>
                  {every ? 'Tick none' : 'Tick all'}
                </button>
              </h2>

              <ul className="tile-grid">
                {list.map((technique) => {
                  const on = known.names.has(technique.name);

                  return (
                    <li key={technique.slug}>
                      <Tile
                        name={technique.name}
                        pressed={on}
                        title={technique.summary}
                        onClick={() => known.set(technique.name, !on)}
                      />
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
