import {
  api,
  navigate,
  shapeFromGeometry,
  useAsync,
  type Collection,
  type Geometry,
} from '@multisudoku/shared';
import { useState } from 'react';
import { AppBar } from './Chrome';
import { DifficultyChoice, PlayWith, useOpening, type Company, type StartPuzzle } from './Choosing';
import { alphabetical, surpriseBags } from './challenges';
import { ShapeGlyph } from './ShapeGlyph';
import { Tile } from './Tile';

interface SurpriseProps {
  collections: Collection[] | null;
  playerName: string;
  playerId: string | null;
  /** The bag the route names, or null while it is still being chosen. */
  shape: string | null;
  /** Public ids of the games open in this browser, which a surprise must not be one of. */
  inProgress: string[];
  onStart: StartPuzzle;
}

/**
 * Surprise me: a shape, a difficulty, and then whichever one the server happens to pick.
 *
 * The shape first because it is the bigger commitment — a 16x16 is an hour and a 9x9 is ten
 * minutes, and that decision is not the same as how hard you want it to be.
 *
 * **Which shapes there are is a question about the store, not about this build**, the same way the
 * weekly challenge's are: every collection whose name begins "Surprise" is a bag, listed under
 * whatever is left of the name. Three sizes used to be written down here and matched by word,
 * which meant a fourth needed a deploy and a bag named anything unexpected was invisible while
 * sitting in the collection listing.
 *
 * Unlike the two challenges, nothing here is dated. These collections are a bag to draw from
 * rather than a series, so their labels — if they have any — are not offered and the whole
 * collection is the pool. The server draws the puzzle: asking a client to pick at random means
 * fetching the list to pick from, which for a bag of any size is the wrong shape of question
 * entirely.
 *
 * And it draws from what is *left*. A surprise that hands back a puzzle already finished, or one
 * half-done in the list of games in progress, is the one outcome this screen cannot afford: the
 * whole promise of it is that you do not know what is coming. The two exclusions travel
 * differently because they are known in different places — the solves are rows on the server and
 * the unfinished games are in this browser — so one is a player id and the other is a list of ids.
 */
export function Surprise({
  collections,
  playerName,
  playerId,
  shape,
  inProgress,
  onStart,
}: SurpriseProps) {
  const found = collections ? surpriseBags(collections) : [];

  // One string rather than one dependency per collection: how many there are is now the store's
  // answer, and a dependency list that changes length between renders is not one React will take.
  const ids = found.map((entry) => entry.collection.id).join(',');

  /**
   * The shape each bag is laid out on, which is what its tile's figure is drawn from.
   *
   * Two steps per bag, because a collection does not name a geometry — a puzzle in it does. One
   * listing row is enough: a bag holds one shape, and the first puzzle in it is as good a witness
   * as the fortieth. What comes back is the arrangement the store actually has, so a bag called
   * "16x16" that somebody filled with 9x9s is drawn as the 9x9 it is rather than as its own name.
   */
  const shapes = useAsync(async () => {
    const pairs = await Promise.all(
      found.map(async ({ key, collection }) => {
        const page = await api.getPuzzles({ collection: collection.id, pageSize: 1 });
        const first = page.puzzles[0];
        if (!first) return [key, null] as const;

        return [key, await api.getGeometry(first.geometryId)] as const;
      }),
    );

    return new Map<string, Geometry | null>(pairs);
  }, [collections === null, ids]);

  const picked = shape ? found.find((entry) => entry.key === shape) ?? null : null;

  if (picked) {
    return (
      <Difficulty
        title={picked.name}
        collectionId={picked.collection.id}
        gridCount={shapes.data?.get(picked.key)?.grids.length ?? 0}
        playerName={playerName}
        playerId={playerId}
        inProgress={inProgress}
        onStart={onStart}
      />
    );
  }

  const missing = collections !== null && found.length === 0;

  return (
    <div className="app">
      <AppBar title="Surprise Me" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {missing && (
          <p className="banner error">
            No collections here are named for this. Each bag is a collection whose name begins
            “Surprise”, and the rest of the name is what it is called here.
          </p>
        )}
        {(!collections || shapes.loading) && <p className="muted pad-in">Loading…</p>}

        {/* Two to a row, glyph and name, as the home screen's tiles are — and no line under the
            name. It used to say "9 symbols, 3x3 blocks", which the figure and the name between
            them already said. An empty bag is a tile that cannot be pressed, which is all the
            line about it was for.

            In alphabetical order, and held back until the figures are in, since an empty bag is
            only known to be empty once its figure has been asked for. */}
        <ul className="tile-grid">
          {(shapes.loading ? [] : alphabetical(found)).map(({ key, name, collection }) => {
            const geometry = shapes.data?.get(key) ?? null;

            return (
              <li key={key}>
                <Tile
                  figure
                  stacked
                  icon={<ShapeGlyph shape={geometry ? shapeFromGeometry(geometry) : null} />}
                  name={name}
                  disabled={collection.count === 0}
                  title={collection.count === 0 ? 'Nothing in it yet' : undefined}
                  onClick={() => navigate(`surprise/${key}`)}
                />
              </li>
            );
          })}
        </ul>
      </div>
    </div>
  );
}

interface DifficultyProps {
  title: string;
  collectionId: string;
  /** How many grids the bag's shape has, which is what decides whether it can be played together. */
  gridCount: number;
  playerName: string;
  playerId: string | null;
  inProgress: string[];
  onStart: StartPuzzle;
}

/**
 * The second screen: how hard, out of what this bag actually holds.
 *
 * The label index answers that even though nothing here is labelled — the puzzles nobody has named
 * come back as a single row, and its difficulties are the collection's. One request instead of one
 * per difficulty asking "is there anything at this level?".
 */
function Difficulty({
  title,
  collectionId,
  gridCount,
  playerName,
  playerId,
  inProgress,
  onStart,
}: DifficultyProps) {
  const { busy, error, open } = useOpening(onStart);

  /** Who the surprise will be played with — an invitation or a challenge — or null for alone. */
  const [company, setCompany] = useState<Company | null>(null);

  const index = useAsync(() => api.getCollectionLabels(collectionId), [collectionId]);

  // Every row of it, because a bag may or may not have names in it and either way the question is
  // what the whole collection holds.
  const available = [...new Set((index.data ?? []).flatMap((row) => row.difficulties))];

  return (
    <div className="app">
      <AppBar title={title} back="surprise" backLabel="The other shapes" playerName={playerName} />

      <div className="scroll">
        {index.loading && <p className="muted pad-in">Loading…</p>}
        {index.error && <p className="banner error">{index.error}</p>}
        {error && <p className="banner error">{error}</p>}

        {!index.loading && !index.error && available.length > 0 && (
          <PlayWith
            playerId={playerId}
            gridCount={gridCount}
            company={company}
            onCompany={setCompany}
          />
        )}

        {/* Held back while the index is in doubt: an empty list of difficulties because the
            request failed is not the same as a collection nothing has measured. */}
        {!index.loading && !index.error && (
          <DifficultyChoice
            available={available}
            busy={busy}
            emptyMessage="Nothing in this collection has been measured yet."
            /* The level is offered from what the collection *holds*, which counts the puzzles
               already played: the index is one request for the whole bag and cannot know what
               this player has done with it. So a level can be on offer and have nothing left
               behind it, and the two empty answers are told apart in words — one of them is a
               store that was never filled here and the other is an evening's worth of work. */
            onChoose={(difficulty) =>
              void open(
                () =>
                  api.getRandomPuzzle({
                    collection: collectionId,
                    difficulty,
                    unsolvedBy: playerId ?? undefined,
                    exclude: inProgress,
                  }),
                playerId || inProgress.length > 0
                  ? 'Nothing new here at that level — you have had them all.'
                  : 'Nothing here is at that difficulty.',
                undefined,
                company ?? undefined,
              )
            }
          />
        )}
      </div>
    </div>
  );
}
