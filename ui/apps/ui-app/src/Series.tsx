import {
  api,
  navigate,
  shapeFromGeometry,
  useAsync,
  type CollectionLabel,
  type Collection,
  type ComposedShape,
  type Geometry,
} from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { useState } from 'react';
import {
  DayStrip,
  DifficultyChoice,
  PlayWith,
  type Company,
  labelledPuzzle,
  solvedOn,
  useOpening,
  useSolvedHere,
  type StartPuzzle,
} from './Choosing';
import { alphabetical, type Series as SeriesKind } from './challenges';
import { ShapeGlyph } from './ShapeGlyph';
import { Tile } from './Tile';

interface SeriesProps {
  /** Which family this is — the weekly challenge, or the monthly one. */
  series: SeriesKind;
  collections: Collection[] | null;
  playerName: string;
  playerId: string | null;
  /**
   * The first segment after the series' own, which is a period when the collections are dated and
   * the shape itself when they are not. Told apart here rather than by the router: only this
   * screen knows that `weekly/clover` is a shape and `weekly/2026-09-14` is a week.
   */
  period: string | null;
  /** The shape, when a period was named first. Null while the shape is still being chosen. */
  variant: string | null;
  /** Public ids of the games open in this browser, for the draw an undated set makes. */
  inProgress: string[];
  onStart: StartPuzzle;
}

/**
 * A dated challenge: a period, a shape, and then a difficulty.
 *
 * One screen for both the weekly and the monthly challenge, which are the same screen — they
 * differ only in what a period is called and how its labels are spelled, and both of those are
 * answers a {@link SeriesKind} carries. Two copies of this file would be two hundred lines apiece
 * and one place for the next fix to be forgotten.
 *
 * Two screens rather than the daily's one, because the shapes are not interchangeable — a clover
 * and a 5-cross are different evenings, and one row per shape per level would be a grid nobody
 * reads. The period is chosen on the first screen because it narrows what the shapes can offer: a
 * week one of them was not set for should say so before it is tapped, not after.
 *
 * The period is in the route, not in component state. Somebody who steps back to February, opens
 * the clover and then presses back has not asked to be returned to this week.
 *
 * **Which shapes there are is a question about the store, not about this build.** Every collection
 * whose name begins with the series' prefix is one, called whatever is left of the name. There
 * used to be three weekly shapes written down here, so making a fourth meant deploying the app,
 * and a collection named anything the list had not anticipated was invisible while sitting in
 * plain sight in the collection listing.
 *
 * The periods on offer are the union of what all of them hold. A week only one was set for is
 * still a week: it shows, with the others saying they have nothing.
 *
 * **And a collection nobody has dated is still a challenge.** Naming the puzzles for the periods
 * they belong to is a thing somebody does in the builder, and until they have, the whole
 * collection is one pool: the strip is not drawn, the shapes offer everything they hold, and the
 * puzzle is drawn at random rather than looked up. Requiring the dates made the screen say
 * "nothing has been set yet" about collections that were full — which is the worst kind of empty
 * state, because it describes the store rather than the convention it has not followed.
 */
export function Series({
  series,
  collections,
  playerName,
  playerId,
  period,
  variant,
  inProgress,
  onStart,
}: SeriesProps) {
  const found = collections ? series.find(collections) : [];

  // One string rather than one dependency per collection: how many there are is now the store's
  // answer, and a dependency list that changes length between renders is not one React will take.
  const ids = found.map((entry) => entry.collection.id).join(',');

  /**
   * Every shape's index, fetched together.
   *
   * One request per collection, and every one of them is wanted on the first screen anyway, to say
   * which shapes were set for the period being looked at. Fetching them again on the second screen
   * would be a round trip to learn what was already on the screen behind it.
   */
  const index = useAsync(async () => {
    const pairs = await Promise.all(
      found.map(async ({ key, collection }) =>
        [key, await api.getCollectionLabels(collection.id)] as const),
    );

    return new Map<string, CollectionLabel[]>(pairs);
  }, [collections === null, ids]);

  /**
   * The figure each shape is laid out on, so a row can show it rather than describe it, and so the
   * rows can be put in order of size.
   *
   * Two steps per shape, because a collection does not name a geometry — a puzzle in it does. One
   * listing row is enough: a challenge collection holds one figure, and the first puzzle in it is
   * as good a witness as the thousandth. The result is the arrangement the store actually has
   * rather than an artist's impression of the word "clover".
   *
   * Separate from the index above rather than folded into it, so that a shape whose picture is
   * missing, or failed to load, still lists its periods and its difficulties. A row with no glyph is
   * a row. The list does wait for the figures, though, so that a tile's glyph does not pop in under
   * a finger a moment after the tile appeared.
   */
  const figures = useAsync(async () => {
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

  const outline = (key: string): ComposedShape | null => {
    const geometry = figures.data?.get(key);

    return geometry ? shapeFromGeometry(geometry) : null;
  };

  const started = Date.now();

  /**
   * Every period on offer, earliest first.
   *
   * The union, because a period is a period whichever shape was set for it, and de-duplicated by
   * going through a Set: the collections overlap on most of them and would otherwise offer the
   * same week once per shape.
   *
   * Sorted by when the period *starts* rather than by its label, which is the difference between
   * the two series and cannot be got round. A week is named for a date and sorts as a string; a
   * month is named `2026 March`, and sorting those as strings lists a year as April, August,
   * December, February.
   */
  const periods = [
    ...new Set(
      [...(index.data?.values() ?? [])]
        .flat()
        .filter((row) => series.isEntry(row.label) && series.at(row.label).getTime() <= started)
        .map((row) => row.label!),
    ),
  ].sort((a, b) => series.at(a).getTime() - series.at(b).getTime());

  // Only the periods that exist are offered, so the one being looked at is one of them or there is
  // none at all. An undated set of collections is the second case, and is not an error.
  const chosen = period && periods.includes(period) ? period : periods.at(-1) ?? '';

  const missing = collections !== null && found.length === 0;

  /** What one shape holds: in the chosen period, or altogether when nothing here is dated. */
  const difficultiesOf = (key: string) => {
    const rows = index.data?.get(key) ?? [];

    return chosen
      ? rows.find((row) => row.label === chosen)?.difficulties ?? []
      : [...new Set(rows.flatMap((row) => row.difficulties))];
  };

  // `weekly/2026-09-14/clover` names both; `weekly/clover` names only the shape, which is the
  // route an undated set produces. A period is always spelled the way the series spells one, so
  // the two cannot be mistaken for each other.
  const named = variant ?? (period && !series.isEntry(period) ? period : null);
  const picked = named ? found.find((entry) => entry.key === named) ?? null : null;

  /** A route into this series, with every segment escaped: a month's label has a space in it. */
  const routeTo = (...segments: string[]) =>
    [series.route, ...segments.filter((segment) => segment.length > 0)]
      .map(encodeURIComponent)
      .join('/');

  if (picked) {
    return (
      <Difficulty
        series={series}
        title={picked.name}
        back={routeTo(chosen)}
        collectionId={picked.collection.id}
        period={chosen}
        available={difficultiesOf(picked.key)}
        gridCount={figures.data?.get(picked.key)?.grids.length ?? 0}
        playerName={playerName}
        playerId={playerId}
        inProgress={inProgress}
        onStart={onStart}
      />
    );
  }

  // Said only when the question was answered and the answer really is "nothing": a request that
  // failed leaves no difficulties either, and blaming the collections for that is a lie.
  const nothing =
    !missing &&
    !index.loading &&
    !index.error &&
    found.length > 0 &&
    found.every((entry) => difficultiesOf(entry.key).length === 0);

  return (
    <div className="app">
      <AppBar title={series.title} back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {missing && (
          <p className="banner error">
            No collections here are named for the {series.title.toLowerCase()}. Each one is a
            collection whose name begins “{series.prefix}”, and the rest of the name is what it is
            called here.
          </p>
        )}
        {(index.loading || figures.loading) && <p className="muted pad-in">Loading…</p>}
        {index.error && <p className="banner error">{index.error}</p>}

        {nothing && (
          <p className="muted pad-in">
            Nothing in these has been measured yet. The shapes appear here as the collections are
            filled and rated.
          </p>
        )}

        {found.length > 0 && !nothing && !index.loading && !figures.loading && (
          <>
            {/* Only where the puzzles carry labels. A collection nobody has named yet is one pool
                rather than a series, and a strip with one entry on it is a control that answers a
                question nobody was asked. */}
            {periods.length > 0 && (
              <DayStrip
                days={periods}
                value={chosen}
                format={series.format}
                describe={series.describe}
                names={series.controls}
                onChange={(next) => navigate(routeTo(next))}
              />
            )}

            <h2 className="section-head">Which shape?</h2>
            {/* Two to a row, as the home screen's tiles are, and in alphabetical order. */}
            <ul className="tile-grid">
              {alphabetical(found).map(({ key, name }) => {
                const none = difficultiesOf(key).length === 0;

                return (
                  <li key={key}>
                    <Tile
                      figure
                      stacked
                      icon={<ShapeGlyph shape={outline(key)} />}
                      name={name}
                      // Only what is *wrong* is said in words. What the shape is, the picture says
                      // better than "four grids around a shared centre" ever did — and an empty one
                      // is the one thing a picture cannot tell you.
                      status={none ? (chosen ? series.nothingSet : 'Nothing measured in it yet') : null}
                      disabled={none}
                      onClick={() => navigate(routeTo(chosen, key))}
                    />
                  </li>
                );
              })}
            </ul>
          </>
        )}
      </div>
    </div>
  );
}

interface DifficultyProps {
  series: SeriesKind;
  title: string;
  back: string;
  collectionId: string;
  /** The period being played, or empty when this collection is a pool rather than a series. */
  period: string;
  available: string[];
  /** How many grids the shape has, which is what decides whether it can be played together. */
  gridCount: number;
  playerName: string;
  playerId: string | null;
  inProgress: string[];
  onStart: StartPuzzle;
}

/**
 * The last screen: one shape, and the levels it holds.
 *
 * Which puzzle that opens depends on whether the collection is dated. **A period names one
 * puzzle**, so it is looked up rather than drawn — whoever opens Tuesday's expert twice gets
 * Tuesday's expert twice, which is what makes it a challenge everyone had the same evening with.
 * **An undated collection names a pool**, so one is drawn from it, and drawn from what is left:
 * the same rule Surprise Me follows, because without it every visit would hand back the first
 * puzzle in the collection for ever.
 */
function Difficulty({
  series,
  title,
  back,
  collectionId,
  period,
  available,
  gridCount,
  playerName,
  playerId,
  inProgress,
  onStart,
}: DifficultyProps) {
  const { busy, error, open } = useOpening(onStart);
  const solved = useSolvedHere(playerId, collectionId);

  /** Who the next puzzle will be played with — an invitation or a challenge — or null for alone. */
  const [company, setCompany] = useState<Company | null>(null);

  return (
    <div className="app">
      <AppBar title={title} back={back} backLabel="The other shapes" playerName={playerName} />

      <div className="scroll">
        {period && <p className="lede">{series.lede(period)}</p>}
        {error && <p className="banner error">{error}</p>}
        <PlayWith
          playerId={playerId}
          gridCount={gridCount}
          company={company}
          onCompany={setCompany}
        />
        <DifficultyChoice
          available={available}
          busy={busy}
          // Only against a period. Over a pool, "you have finished this level" would be true after
          // one puzzle out of ten and would read as "there is nothing left here".
          solved={period ? solvedOn(solved.data, period) : undefined}
          emptyMessage={
            period
              ? 'Nothing was set for this shape then.'
              : 'Nothing here has been measured yet.'
          }
          onChoose={(difficulty) =>
            void open(
              () =>
                period
                  ? labelledPuzzle(collectionId, period, difficulty)
                  : api.getRandomPuzzle({
                      collection: collectionId,
                      difficulty,
                      unsolvedBy: playerId ?? undefined,
                      exclude: inProgress,
                    }),
              period
                ? 'There is nothing at that difficulty then.'
                : 'Nothing new here at that level — you have had them all.',
              undefined,
              company ?? undefined,
            )
          }
        />
      </div>
    </div>
  );
}
