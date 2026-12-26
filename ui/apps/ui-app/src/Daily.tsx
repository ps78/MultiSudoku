import { useState } from 'react';
import { api, useAsync, type Collection } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import {
  DayStrip,
  DifficultyChoice,
  labelledPuzzle,
  PlayWith,
  solvedOn,
  useOpening,
  useSolvedHere,
  type Company,
  type StartPuzzle,
} from './Choosing';
import { DAILY, findCollection, isDateLabel, today } from './challenges';

interface DailyProps {
  collections: Collection[] | null;
  playerName: string;
  playerId: string | null;
  onStart: StartPuzzle;
}

/**
 * The daily challenge: a day, and then how hard you want that day to be.
 *
 * One screen rather than two, because the two questions are not a sequence — most visits are "the
 * one for today, at the level I usually play", and making the day a screen of its own would put a
 * tap in front of that for no gain. The day it opens on is today when today has a puzzle, and the
 * most recent one that does otherwise.
 *
 * Nothing later than today is ever on the list. The store is filled a year ahead, which is what
 * makes a daily challenge possible at all, and a screen that let somebody open next March's would
 * be handing out the answers to a series that has not happened.
 */
export function Daily({ collections, playerName, playerId, onStart }: DailyProps) {
  const collection = collections ? findCollection(collections, DAILY) : null;
  const { busy, error, open } = useOpening(onStart);

  const index = useAsync(
    () => (collection ? api.getCollectionLabels(collection.id) : Promise.resolve([])),
    [collection?.id],
  );

  const solved = useSolvedHere(playerId, collection?.id ?? null);

  // Dates only, and only the ones that have happened. A label somebody typed by hand is not a day
  // of the series and has no place on a calendar; a label in the future is a puzzle that has not
  // been set yet.
  const now = today();
  const days = (index.data ?? [])
    .filter((row) => isDateLabel(row.label) && row.label <= now)
    .map((row) => row.label!)
    .sort();

  const fallback = days.includes(now) ? now : days.at(-1) ?? '';
  const [chosen, setChosen] = useState<string | null>(null);
  const day = chosen !== null && days.includes(chosen) ? chosen : fallback;

  const available = (index.data ?? []).find((row) => row.label === day)?.difficulties ?? [];

  /** The friend the next puzzle is a challenge to, or null to play it alone. */
  const [company, setCompany] = useState<Company | null>(null);

  return (
    <div className="app">
      <AppBar title="Daily Challenge" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {collections && !collection && (
          <p className="banner error">
            No collection here is named for the daily challenge. The puzzles come from one called
            “Daily Challenges 9x9 Sudoku”.
          </p>
        )}
        {index.loading && <p className="muted pad-in">Loading…</p>}
        {index.error && <p className="banner error">{index.error}</p>}
        {error && <p className="banner error">{error}</p>}

        {/* Only when the question was actually answered. A request that failed leaves no days
            either, and saying "nothing has been set" about it blames the collection for what the
            server did — which is the banner above and this line disagreeing on one screen. */}
        {collection && !index.loading && !index.error && days.length === 0 && (
          <p className="muted pad-in">
            Nothing has been set yet. The days appear here as the collection is filled.
          </p>
        )}

        {days.length > 0 && (
          <>
            <DayStrip days={days} value={day} onChange={setChosen} />
            {/* A daily is one grid, so the only company on offer is a duel. */}
            <PlayWith playerId={playerId} gridCount={1} company={company} onCompany={setCompany} />
            <h2 className="section-head">How hard would you like it?</h2>
            <DifficultyChoice
              available={available}
              busy={busy}
              solved={solvedOn(solved.data, day)}
              onChoose={(difficulty) =>
                void open(
                  () => labelledPuzzle(collection!.id, day, difficulty),
                  'That day has nothing at that difficulty.',
                  undefined,
                  company ?? undefined,
                )
              }
            />
          </>
        )}
      </div>
    </div>
  );
}
