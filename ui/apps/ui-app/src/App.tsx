import { Suspense, lazy, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  ApiError,
  SudokuGrid,
  api,
  boardFromCells,
  cellsHolding,
  clearCell,
  completedHouses,
  countFilled,
  countSymbol,
  describeRating,
  emptyBoard,
  finishedSymbol,
  formatDuration,
  givenIds,
  HostTag,
  houses,
  marksAt,
  marksPerCell,
  rememberBackend,
  savePdf,
  navigate,
  pdfFileName,
  peerIds,
  placeValue,
  puzzleFromClues,
  puzzlePdf,
  sameBoard,
  setManyMarks,
  supportsColorMode,
  symbolQuota,
  symbolColors,
  toggleMark,
  useAsync,
  useColorMode,
  useGridKeyboard,
  useLayout,
  useRouteSegments,
  useStopwatch,
  useTheme,
  valueAt,
  withValue,
  type Board,
  type BoardCallout,
  type CellTone,
  type CoopCell,
  type CoopGame,
  type DrawableCell,
  type Duel,
  type Hint,
  type Player,
  type PlayerResult,
  type Puzzle,
  type RestorePoint,
  type Strategy,
} from '@multisudoku/shared';
import { Account } from './Account';
import { applyBackground, readBackground } from './background';
import { BoardZoom, type Reveal } from './BoardZoom';
import { MONTHLY, WEEKLY, puzzleHeading } from './challenges';
import type { Company, Review, StartPuzzle } from './Choosing';
import { ColorToggle } from './ColorMode';
import { clearCells, togetherState, useCoop } from './coop';
import { Daily } from './Daily';
import { isLive, ownFilled, useDuel } from './duel';
import { DuelBars, DuelOverlay } from './DuelBoard';
import { Fireworks } from './Fireworks';
import { solver } from './engine';
import { useFlashes } from './flashes';
import { buildStages, type PatternView, type Stage } from './stages';
import { CentralLeaderboard } from './CentralLeaderboard';
import { Friends } from './Friends';
import { describeHelp, type Help } from './help';
import { Home } from './Home';
import { Leaderboard } from './Leaderboard';
import { BackIcon, LockIcon, PrintIcon, TickIcon } from './Icons';
import { Drill } from './Drill';
import { Learn } from './Learn';
import { PadButton } from './PadButton';
import { Practice } from './Practice';
import { SolutionPath } from './SolutionPath';
import { usePracticeProgress } from './practiceProgress';
import { useAutoClearMarks, useKnownTechniques, useSoundEffects } from './preferences';
import { Progress } from './Progress';
import { Series } from './Series';
import { Settings } from './Settings';
import { SignIn } from './SignIn';
import { installButtonSounds, playSound } from './sound';
import { Stake } from './Stake';
import { Stats } from './Stats';
import { Surprise } from './Surprise';
import { Technique } from './Technique';
import { Techniques } from './Techniques';
import { useUpdate } from './update';

// The scan lab is a spike (docs/ar-plan.md, M0) reached only by its address, so it is fetched only
// when somebody goes there rather than adding to every visit's download.
const ScanLab = lazy(() => import('./scan/ScanLab').then((module) => ({ default: module.ScanLab })));
// The scan screen, fetched only when opened — or, in an installed app, once the page is idle, so
// that a scan works with no signal (`keepScannerOffline`). Its worker carries the reader's weights.
const Scan = lazy(() => import('./scan/Scan').then((module) => ({ default: module.Scan })));
// The cube lab, a prototype of the 3D cube (ui/labs/cube), fetched only when it is opened. It brings
// its own stylesheet, top bar and games, and is drawn over the whole window.
const CubeLab = lazy(() => import('cube-lab').then((module) => ({ default: module.CubeLab })));
import {
  adoptLocalGames,
  checkKey,
  createSaver,
  hasStarted,
  openPuzzleIds,
  paperBoard,
  resumeGame,
  toSaveRequest,
  type GameWrite,
} from './saves';
import { choosePlayer, chosenPlayer, hintKey } from './player';

/**
 * How long the display over a finished board lasts.
 *
 * Long enough to be a celebration and short enough not to become something to be dismissed: it
 * takes itself away, so there is no button for getting rid of it and nothing between the player and
 * the board they have just finished.
 */
const CELEBRATION_MS = 7000;

/**
 * How often the home screen asks whether anybody has asked to play together.
 *
 * Asking is a cheap read and there are two people in a household; a stream per player for this
 * would be a second connection held open on every phone for the sake of a tile.
 */
const TOGETHER_POLL_MS = 20_000;

/**
 * How often the home screen asks whether anybody has challenged this player. Shorter than the games
 * together, because a challenge is somebody sitting in front of a waiting screen right now.
 */
const DUEL_POLL_MS = 5_000;

/** Where the cube lab's top bar leads: its two views, and back to the home screen. */
const CUBE_LINKS = { planes: '#cube', space: '#cube/space', home: '#' };

/**
 * The board and everything it can be rewound to.
 *
 * These live in one piece of state rather than two because undo has to move both together. Held
 * apart, undo would have to update one from inside the other's updater — which React does not
 * guarantee will run, and which quietly dropped every undo after the first.
 */
interface Session {
  board: Board;
  history: Board[];
}

/**
 * The player: a way in, a board, and everything the board needs.
 *
 * Two halves. The screens before a puzzle is open are addressed by the hash route — home, the three
 * challenges, the games in progress, the explanations, settings, statistics, who is playing — and
 * each is a file of its own. The board is not a route: it is a puzzle held in state, so that
 * leaving one returns to whichever screen it was opened from without that screen having to be
 * remembered anywhere.
 *
 * The routes that outrank an open board are `learn`, which is how the "why?" beside a hint gets
 * to the technique's page and back to the puzzle exactly as it was, and `practice`, which that page
 * links to. A practice board is a board of its own, so leaving it comes back to the puzzle too.
 */
/**
 * When a restore point was saved, the way a question about going back to it says so: the time
 * alone today, and the day as well before that — "at 14:32", "on 3 Oct at 14:32".
 */
function describeSaved(savedAt: string): string {
  const saved = new Date(savedAt);
  const time = saved.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });

  if (saved.toDateString() === new Date().toDateString()) return `at ${time}`;

  return `on ${saved.toLocaleDateString(undefined, { day: 'numeric', month: 'short' })} at ${time}`;
}

/** A puzzle's answer as it is being fetched, and — once it has come — as it came. */
interface Answer {
  /** Which puzzle it is the answer to: its shape and its clues, which are what the solver is given. */
  key: string;
  values: Promise<string | null>;
  /** The same answer, readable without waiting, once it is here. Undefined until then. */
  settled?: string | null;
}

function answerKey(puzzle: Puzzle): string {
  return `${puzzle.geometryId}:${puzzle.values}`;
}

/**
 * The cells whose entered value is not the answer. Clues are not entries and are never wrong; an
 * empty cell has nothing to be wrong with.
 */
function wrongCells(values: string, solution: string, givens: ReadonlySet<number>): Set<number> {
  const wrong = new Set<number>();
  for (let i = 0; i < values.length; i++) {
    const entered = valueAt(values, i);
    if (entered !== null && !givens.has(i) && entered !== valueAt(solution, i)) wrong.add(i);
  }
  return wrong;
}

export function App() {
  const [puzzle, setPuzzle] = useState<Puzzle | null>(null);
  const [session, setSession] = useState<Session>(() => ({ board: emptyBoard(''), history: [] }));

  /**
   * The game together the open puzzle is being played as, or null for a board of the player's own.
   *
   * Set by opening one, and by asking a friend from a difficulty screen. While it is set the board
   * is not `session`'s but the shared one `useCoop` keeps in step with the server: the grids are
   * split between the two, Undo is the server's, the clock is shared, and nothing is written to the
   * player's own games in progress — the shared game is its own row.
   */
  const [coopGame, setCoopGame] = useState<CoopGame | null>(null);

  /**
   * The duel the open puzzle is being raced as, or null for a board that is not one.
   *
   * The board is still this player's own — `session`, with its own undo — but nothing of it is
   * kept as a game in progress, Check, Hint and the restore point are not offered, and the clock is
   * the race's: from the start the server set, on both devices alike. `useDuel` keeps it in step.
   */
  const [duelGame, setDuelGame] = useState<Duel | null>(null);

  /** Whether the verdict over a decided duel has been put away, to look at the board or finish it. */
  const [verdictSeen, setVerdictSeen] = useState(false);
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [marksMode, setMarksMode] = useState(false);

  /**
   * Whether the pad and the row of actions below it answer at all.
   *
   * Panning and zooming the board is a two-finger gesture with no capture on the first finger — see
   * BoardZoom — and a hand spread wide enough to pinch a small board often lands a fingertip on the
   * pad underneath it, which types a stray symbol or, worse, presses Restart. Locking is the escape
   * from that: every key below turns inert and only this button, up where a stray touch is not
   * reaching, turns them back on.
   */
  const [locked, setLocked] = useState(false);
  const [hint, setHint] = useState<Hint | null>(null);
  // one more for every answer to Hint, so the ring lands again even when the answer is the same —
  // a press that changed nothing on screen would look like a press that did not register
  const [hintShown, setHintShown] = useState(0);
  /**
   * Which hint "More…" was pressed on, by its `hintShown`, so the next hint starts out as the
   * plain ring again without anything having to remember to switch this off. Showing the pattern
   * is not asking again: it came with the hint, so it is neither a request nor a hint key, and the
   * solve is recorded exactly as it would have been without it.
   */
  const [hintMore, setHintMore] = useState<number | null>(null);
  // the hint names a technique, and its explanation page is addressed by a slug rather than that
  // name, so the catalogue is fetched once to translate between the two
  const [strategies, setStrategies] = useState<Strategy[] | null>(null);
  const [solution, setSolution] = useState<string | null>(null);
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  /**
   * The distinct hints this solve has needed.
   *
   * A set rather than a count: pressing Hint twice without touching the board returns the identical
   * step, and counting presses would measure the finger rather than the help. Kept with the saved
   * game, so leaving a puzzle and coming back does not wipe the record of how much help it took.
   */
  const [hintsUsed, setHintsUsed] = useState<ReadonlySet<string>>(new Set());

  /**
   * Whether this attempt has had its marks filled in for it.
   *
   * A flag rather than a count, because the offer is made once: the button appears only on a grid
   * with no marks at all and is gone the moment there is one. And it does not go back to false —
   * undoing the fill takes the marks off the board, not the fact that they were read. That is how
   * the hint set behaves too, and for the same reason: what is being recorded is the help that was
   * had, not the help still visible at the end.
   */
  const [marksFilled, setMarksFilled] = useState(false);

  /**
   * The distinct boards this attempt has been checked on.
   *
   * A set for the same reason the hints are one: pressing Check twice without changing anything is
   * asking the same question twice, and the second answer says nothing new. Keyed by the values on
   * the board, which are all a check looks at. The check the app makes on its own when the last cell
   * goes in is not one of these — nobody asked for it.
   */
  const [checks, setChecks] = useState<ReadonlySet<string>>(new Set());

  /**
   * Whether the last attempt to write the game down failed. Said on the status line until a later
   * one goes through, because a game that is quietly not being saved is a game that will be lost.
   */
  const [saveFailed, setSaveFailed] = useState(false);

  /** Whether the leaderboard for the open puzzle is showing. */
  const [standings, setStandings] = useState(false);

  /** What this player's record for the open puzzle is, once it has been recorded. */
  const [record, setRecord] = useState<PlayerResult | null>(null);

  /**
   * The solve already on record for the open puzzle, when this board is known to be another go at
   * it: set by Play again, from the review it was pressed on. Finishing it adds nothing to the
   * standings — the record keeps the first solve — so this is what the board says it is worth.
   *
   * Only known on that path. A solved puzzle opened again from a challenge screen is not looked up,
   * and reads as a first go until it is finished and the record says otherwise.
   */
  const [replaying, setReplaying] = useState<Help | null>(null);

  /**
   * The board this player put aside on the open puzzle: null when there is none, and undefined
   * while that is not known yet — or could not be found out.
   *
   * Three states rather than two because only a definite "none" switches Restore off. A request
   * that failed leaves the button on, and pressing it asks again, so a hiccup on opening does not
   * strand a board somebody saved.
   */
  const [restorePoint, setRestorePoint] = useState<RestorePoint | null | undefined>(undefined);

  /**
   * Something the app has just done at the player's request and wants to say so — that a restore
   * point was saved, or gone back to. Shown on the status line until the board next changes.
   */
  const [notice, setNotice] = useState<string | null>(null);

  /**
   * The solve this board is being *looked at* from, or null when it is being played.
   *
   * History opens a finished evening, and what somebody wants from one is to see how it came out —
   * so the board fills with the answer, nothing is editable, and the clock shows the reading the
   * solve stopped at. It is also what keeps a look from counting as a play: the effects that save a
   * board, file a solve and throw a save away all stand down while this is set, because a complete
   * and correct grid is exactly what they are watching for.
   */
  const [review, setReview] = useState<Review | null>(null);

  /**
   * Whether the display over the finished board is playing.
   *
   * State rather than derived from "the board is right", because it is an *event* — it starts when
   * the last cell goes in and it ends a few seconds later, while the board goes on being solved for
   * as long as somebody looks at it. Derived, it would restart on every render and never stop.
   */
  const [celebrating, setCelebrating] = useState(false);

  /**
   * What the board is lighting up right now: a value going in, a house completed, a check's
   * verdict. Each is an event that plays out and goes by itself, like the display above — see
   * `useFlashes` for why they are a list rather than one each.
   */
  const { flashes, flash, clear: clearFlashes } = useFlashes();

  /**
   * Who the server says this browser is, and how it expects somebody to become anybody.
   *
   * Both in one question, asked before anything is rendered, because the two ways in need different
   * screens: a published host wants an address and a code, and a household machine still takes a
   * name off a list. Which one this is comes from `/api/health` rather than from a 401, because a
   * 401 is also what an expired session looks like, and the two want opposite responses.
   */
  const identity = useAsync(async () => {
    const health = await api.health();

    // Which backend answered, handed to the store the badge reads. Written from here rather than
    // left to HostTag's own asking, because this request has already been made: the app needs
    // `signIn` before it renders anything either way.
    rememberBackend(health);

    return { mode: health.signIn, player: health.signIn === 'code' ? await api.me() : null };
  }, []);

  /** Set by signing in, so that the app appears without a second trip to the server. */
  const [signedIn, setSignedIn] = useState<Player | null>(null);
  const [chosen, setChosen] = useState<string | null>(chosenPlayer);

  const me = signedIn ?? identity.data?.player ?? null;
  const mode = identity.data?.mode ?? 'code';

  // The one place the two ways in become the same thing again. Everything downstream - recording a
  // solve, marking what has already been played - only knows that there is a player id or there is
  // not, which is why none of it had to change.
  const playerId = mode === 'code' ? me?.id ?? null : chosen;

  // Not asked for until there is somebody to ask as: before signing in every player endpoint
  // answers 401, and firing one anyway would put a failure in the console that is not a fault.
  const ready = mode === 'choose' || me !== null;
  const players = useAsync(() => (ready ? api.getPlayers() : Promise.resolve([])), [ready]);

  const route = useRouteSegments();

  /**
   * The last route that was a screen of its own rather than one drawn over the board, which is
   * where the solution path's Back goes: the board, when a puzzle is open — any such route shows
   * it — and otherwise the screen the path was opened from, Scan for one.
   */
  const underneath = useRef('');
  useEffect(() => {
    if (!['learn', 'practice', 'path'].includes(route[0] ?? '')) underneath.current = route.join('/');
  }, [route]);

  /**
   * Every collection in the store, read once.
   *
   * Held here rather than in the three challenge screens because all three ask the same question of
   * it — "which collection is mine?" — and a screen that fetched it on mount would spend a round
   * trip on that before it could show anything. `null` means it has not arrived yet, which is not
   * the same as an empty store.
   */
  const collections = useAsync(
    () => (ready ? api.getCollections() : Promise.resolve([])),
    [ready],
  );

  const playerName = me?.name ?? players.data?.find((p) => p.id === playerId)?.name ?? 'you';

  /**
   * Hands over the games this browser kept before they moved to the server, once, to whoever is
   * playing. Before the list is first asked for, so that what comes back already has them in it.
   */
  const [adopted, setAdopted] = useState(false);

  useEffect(() => {
    if (!ready || !playerId) return;

    let live = true;

    void adoptLocalGames(playerId)
      .catch(() => 0)
      .then(() => {
        if (live) setAdopted(true);
      });

    return () => {
      live = false;
    };
  }, [playerId, ready]);

  /**
   * The games this player is part-way through, held here rather than read where it is shown.
   *
   * Two screens show them — the home screen's top tile and the list behind it — and both have to
   * agree after a game is discarded or left, so there is one copy and both are handed it.
   */
  const games = useAsync(
    () => (ready && playerId && adopted ? api.getSavedGames(playerId) : Promise.resolve(null)),
    [ready, playerId, adopted],
  );
  const refreshGames = games.reload;

  /**
   * The puzzles this player is part-way through, by id.
   *
   * Handed to the surprise screen, which must not draw one of them: half a grid already entered is
   * the opposite of a surprise.
   */
  const inProgress = useMemo(() => openPuzzleIds(games.data ?? []), [games.data]);

  /**
   * Whether somebody is waiting on an answer to a friend request, for the home screen to say so.
   * Asked again whenever the home screen comes back, which is where it is shown.
   */
  const friends = useAsync(
    () => (ready && playerId ? api.getFriends(playerId) : Promise.resolve(null)),
    [ready, playerId, route[0]],
  );

  /**
   * The games together this player is in: invitations nobody has answered, and games going.
   *
   * Held here for the reason the games in progress are — the home screen shows the invitations and
   * the list of games shows them all, and the two have to agree once one is joined or left. Asked
   * again whenever a screen changes or a puzzle is left, and every so often while the home screen
   * is up: an invitation is somebody waiting, and the home screen is where they are waiting to be
   * seen.
   */
  const together = useAsync(
    () => (ready && playerId ? api.getCoopGames(playerId) : Promise.resolve(null)),
    [ready, playerId, route[0], puzzle === null],
  );
  const refreshTogether = together.reload;
  const onHome = puzzle === null && !route[0];

  useEffect(() => {
    if (!onHome || !ready || !playerId) return;

    const timer = window.setInterval(refreshTogether, TOGETHER_POLL_MS);
    return () => window.clearInterval(timer);
  }, [onHome, playerId, ready, refreshTogether]);

  /**
   * The duels this player has been in: the open ones are notices on the home screen — a challenge to
   * answer, one of their own waiting for an answer, one still running — and the decided ones are the
   * duel points on the leaderboard.
   */
  const duels = useAsync(
    () => (ready && playerId ? api.getDuels(playerId) : Promise.resolve(null)),
    [ready, playerId, route[0], puzzle === null],
  );
  const refreshDuels = duels.reload;

  useEffect(() => {
    if (!onHome || !ready || !playerId) return;

    const timer = window.setInterval(refreshDuels, DUEL_POLL_MS);
    return () => window.clearInterval(timer);
  }, [onHome, playerId, ready, refreshDuels]);

  /**
   * Where the game's writes queue up — see {@link createSaver}. One for the life of the app: it is
   * the order of writes that matters, and that order runs across puzzles as well as within one.
   */
  const saverRef = useRef<ReturnType<typeof createSaver> | null>(null);
  if (!saverRef.current) saverRef.current = createSaver((ok) => setSaveFailed(!ok));
  const saver = saverRef.current;

  const choose = useCallback((id: string | null) => {
    choosePlayer(id);
    setChosen(id);
  }, []);

  /**
   * Signs this device out and goes back to the sign-in screen.
   *
   * The session row is revoked as well as the cookie cleared, so a token that was copied somewhere
   * stops working rather than merely being forgotten here. Games in progress stay on the server,
   * against the player, and are there again when they sign back in — on this device or another.
   */
  const signOut = useCallback(async () => {
    try {
      await api.signOut();
    } finally {
      setSignedIn(null);
      identity.reload();
    }
  }, [identity.reload]);

  const theme = useTheme();
  const colors = useColorMode();

  /**
   * Whether entering a value rubs that symbol out of the marks it has just ruled out.
   *
   * Owned here rather than read where it is used, because the screen that changes it and the board
   * that obeys it are two different components: a copy read straight out of storage on the board
   * would be a setting that only took effect after a reload.
   */
  const autoClearMarks = useAutoClearMarks();

  /**
   * Whether the app makes any sound, and the one listener that makes every button click.
   *
   * Installed up here, above every early return, so the sign-in screen's buttons click as well — and
   * once, for the life of the app, rather than by each screen: see `installButtonSounds`.
   */
  const soundEffects = useSoundEffects();
  useEffect(() => installButtonSounds(), []);
  useEffect(() => {
    if (!import.meta.env.PROD) return;
    void import('./scan/offline').then((module) => module.keepScannerOffline());
  }, []);

  /**
   * The techniques this player says they can use, against which a puzzle is called within reach.
   *
   * Held here for the same reason the setting above it is: the screen that edits the list and the
   * board that reads it are two different components.
   */
  const known = useKnownTechniques();
  const practice = usePracticeProgress();

  /**
   * Whether a newer build has been deployed since this copy was opened.
   *
   * "Safe to reload" is "there is no puzzle open". An installed app that is resumed never navigates
   * and so never picks up a deploy on its own, and the moment it comes back to the front is the
   * moment to fix that — but only when doing so costs nothing. A board survives a reload, being
   * written to the server a moment after every change; the sitting around it does not.
   */
  const update = useUpdate(puzzle === null);

  /**
   * Puts the chosen background on the document.
   *
   * The inline script in `index.html` has already done this before first paint, so this is not what
   * avoids a flash — it is what makes the app right when that script could not run, in the same way
   * and for the same reason `useTheme` restates the theme.
   */
  useEffect(() => applyBackground(readBackground()), []);

  const layout = useLayout(puzzle?.geometryId ?? null);

  /** Lights up the cells the other player has just changed, in their colour. */
  const partnerMoved = useCallback(
    (cells: CoopCell[]) => flash({ kind: 'partner', cellIds: cells.map((cell) => cell.id) }),
    [flash],
  );

  const coop = useCoop(coopGame, playerId, layout.data, partnerMoved);

  const board = coop ? coop.board : session.board;
  const givens = useMemo(() => (puzzle ? givenIds(puzzle) : new Set<number>()), [puzzle]);

  /** Every row, column and block of the figure, for saying which of them a value has completed. */
  const allHouses = useMemo(() => (layout.data ? houses(layout.data) : []), [layout.data]);

  /** How many times each symbol is on a full board: once a block. */
  const quota = useMemo(() => (layout.data ? symbolQuota(layout.data) : 0), [layout.data]);

  const symbols = layout.data?.geometry.symbols ?? [];

  // Colour mode is only offered where there are that many colours to tell apart, and the pad is
  // where the legend lives: each key keeps its character next to the swatch it writes, so the
  // number keys still mean what they meant when the board showed digits.
  const colorable = supportsColorMode(symbols);
  const showColors = colors.on && colorable;
  const padColors = useMemo(() => (showColors ? symbolColors(symbols) : null), [showColors, symbols]);
  const filled = countFilled(board.values);
  const total = layout.data?.geometry.summary.cellCount ?? 0;
  const done = total > 0 && filled === total;

  /**
   * What is known about how hard this puzzle is, for the header.
   *
   * The same three-way distinction the challenge screens draw — measured by this catalogue, measured
   * by an older one, or merely claimed by the source. The numbers come with it when there are any:
   * they are what separates two expert puzzles that cost twenty deductions and two hundred.
   */
  const rating = useMemo(() => (puzzle ? describeRating(puzzle) : null), [puzzle]);
  const score = puzzle?.rating?.metrics?.totalScore ?? null;

  /**
   * What an average move in the measured solve cost — the total score over the deductions.
   *
   * Shown beside the total because the two answer different questions and only one of them travels:
   * the total grows with the board, so a cross puzzle outscores a 9×9 that is harder to sit down
   * with, and a player comparing today's four challenges is comparing four different shapes. The
   * effort is per move, so it compares.
   */
  const effort = puzzle?.rating?.metrics?.effort ?? null;

  /**
   * Whether this puzzle's measured solve used nothing outside what the player says they know.
   *
   * **Read off the stored rating; nothing is solved to find out.** `strategyCounts` is what the
   * rating pass recorded of the solve it ran, and it comes with a puzzle asked for by id — so this
   * is a set comparison over data already on the screen, not a second solve costing seconds.
   *
   * Four things all have to hold, and each of them is a way the mark could otherwise lie:
   *
   * - somebody has ticked something, or an empty set would vacuously match a puzzle needing
   *   nothing, and every puzzle would be marked for a player who has said nothing at all;
   * - the rating is the current catalogue's, because a technique list from an older one names
   *   techniques this build may have renamed, dropped or re-banded — the same reason a stale
   *   difficulty is shown in brackets rather than as fact;
   * - the solve *finished*, since on one that did not, `strategyCounts` is what the solver managed
   *   before giving up, and "these techniques were enough" is the one thing it does not say;
   * - the count is not empty, which is a rating written before the counts were kept.
   *
   * The comparison is by name because that is how the store keys them. A technique renamed since
   * the rating was taken matches nothing and the puzzle goes unmarked, which is the right way for
   * this to fail: the mark is a promise, so its absence has to be the cheap answer.
   */
  const withinReach = useMemo(() => {
    const rating = puzzle?.rating;
    if (known.names.size === 0 || !rating?.current || !rating.solved) return false;

    const used = Object.keys(rating.strategyCounts ?? {});

    return used.length > 0 && used.every((name) => known.names.has(name));
  }, [known.names, puzzle]);

  /** What it needed, for the mark to be able to say so rather than merely claim it. */
  const techniquesUsed = Object.keys(puzzle?.rating?.strategyCounts ?? {});

  /** Cells that disagree with the stored solution, once the player has asked to be checked. */
  const wrongIds = useMemo(
    () => (solution ? wrongCells(board.values, solution, givens) : new Set<number>()),
    [givens, solution, board.values],
  );

  /**
   * Whether the open puzzle is known to be finished *and* right.
   *
   * Both halves matter. A full board is not a solved one, and the check that tells them apart needs
   * the solution — which the effect that finishes a puzzle fetches without being asked the moment
   * the last cell goes in, so this becomes true at the same moment the "Solved" line appears.
   *
   * Declared here rather than beside the effect that celebrates it, because three things read it
   * and two of them are further up: a finished board is no longer a game in progress, so neither
   * the autosave nor leaving the puzzle writes one down.
   */
  const solved = done && solution !== null && wrongIds.size === 0;

  /**
   * Whether the clock has stopped because the board is finished: full, and not known to be wrong.
   *
   * Full rather than {@link solved}, because solved has to wait for the solution to come back from
   * the server, and the time that takes is not the player's — the run ends when the last cell goes
   * in. "Not known to be wrong" rather than "known to be right" for the same reason: until the
   * verdict is in the board is presumed finished, and if it comes back wrong the clock picks up
   * again, since putting it right is still part of the solve.
   */
  const finished = done && wrongIds.size === 0;

  const duel = useDuel(duelGame, playerId, session.board.values, puzzle !== null && !finished);

  // Counts while this puzzle is open and this window is the one being looked at, so the reading is
  // time spent on the puzzle rather than time since it was opened — and only until it is finished.
  // Not while a finished board is being looked at, either: the reading it shows then is what the
  // recorded solve took, and a clock ticking on top of it would be counting the looking.
  //
  // Not on a shared board either, whose clock is the game's: the server counts it while either
  // player has the board open, and both records are filed with that one reading.
  //
  // Nor in a duel, whose clock is the race's: from the start the server set, the same on both
  // devices, and not paused by looking away — the other player is not paused either.
  const clock = useStopwatch(puzzle !== null && review === null && !finished && !coop && !duelGame);
  const elapsedMs = coop ? coop.elapsedMs : duel ? duel.elapsedMs : clock.elapsedMs;

  /**
   * The help this attempt has had, as the record would be filed with it: on a shared board the
   * game's — a hint either player asked for counts for both — and otherwise this player's own.
   */
  const help = coop
    ? {
        hintsUsed: coop.status.hintKeys.length,
        checks: coop.status.checkKeys.length,
        marksFilled: coop.status.marksFilled,
      }
    : { hintsUsed: hintsUsed.size, checks: checks.size, marksFilled };

  /**
   * Whether to offer to fill the marks in.
   *
   * Only on a grid that has none — the offer is to do the bookkeeping nobody has started, and once
   * there is a single mark on the board the player has started it themselves. Filling over the top
   * of their reasoning is not what this is for, so the button goes rather than growing a warning.
   *
   * `marks` never holds an empty entry: both {@link toggleMark} and {@link setManyMarks} delete a
   * cell whose last mark comes off, so the size is the count of marked cells and not of cells that
   * have ever been marked.
   */
  //
  // On a shared board it is the cells that are this player's alone that are asked about, not every
  // cell they may write in. The blocks the two halves overlap in are filled by whichever of them
  // filled first, and counting those would take the button away from the other before they had
  // marked anything of their own.
  const canFillMarks =
    !review &&
    !solved &&
    !(duelGame && !duel?.canPlay) &&
    (coop
      ? !coop.over && !coop.iLeft && ![...board.marks.keys()].some((id) => coop.own.has(id))
      : board.marks.size === 0);

  /**
   * The hint's whole pattern, drawn the way a worked example draws its last stage — the shape, the
   * houses and links that make it work, and the marks it removes or the value it places — but over
   * the player's own board and marks. Everything outside the argument is faded back, as on the
   * technique page.
   */
  const hintPattern = useMemo((): Stage | null => {
    if (hintMore !== hintShown || !hint?.step || !hint.pattern) return null;

    const places = hint.step.type === 'Cell';
    const view: PatternView = {
      values: board.values,
      annotations: hint.pattern,
      eliminations: places ? [] : hint.step.changes,
      placements: places ? hint.step.changes : [],
      note: hint.note ?? undefined,
    };

    const [, argument, conclusion] = buildStages(view);
    if (!argument || !conclusion) return null;

    // the conclusion stage dims nothing, the argument stage does not yet show the targets: fade
    // what neither of them is about
    const dimmed = new Set(argument.dimmed);
    for (const change of hint.step.changes) dimmed.delete(change.cellId);
    return { ...conclusion, dimmed };
  }, [board.values, hint, hintMore, hintShown]);

  const tones = useMemo(() => {
    const map = new Map<number, CellTone>();
    // Not in a duel, where a full board is judged but its cells are not named: that would be the
    // Check a duel does not offer, handed over one full board at a time.
    if (!duelGame) for (const id of wrongIds) map.set(id, 'error');
    // a tone is drawn over a role's tint, so the yellow would hide the pattern's colours
    if (!hintPattern) for (const change of hint?.step?.changes ?? []) map.set(change.cellId, 'highlight');
    for (const id of hint?.wrongValues ?? []) map.set(id, 'error');
    for (const id of hint?.missingCandidates ?? []) map.set(id, 'error');
    if (selectedId !== null && !map.has(selectedId)) map.set(selectedId, 'selected');

    // the other player's half, set back, so which half is yours is there to see at a glance
    for (const id of coop?.foreign ?? []) if (!map.has(id)) map.set(id, 'foreign');

    return map;
  }, [coop?.foreign, duelGame, hint, hintPattern, selectedId, wrongIds]);

  /**
   * The hint's cells, ringed as well as tinted: the tint alone was a cell among eighty that had to
   * be searched for. In the error colour when what the hint found is a mistake on the board, the
   * same split the status line makes.
   */
  const callouts = useMemo((): BoardCallout[] => {
    if (!hint) return [];

    const mistakes = [...hint.wrongValues, ...hint.missingCandidates];
    if (mistakes.length > 0) return [{ key: hintShown, tone: 'error', cellIds: mistakes }];

    const cellIds = (hint.step?.changes ?? []).map((change) => change.cellId);
    return cellIds.length > 0 ? [{ key: hintShown, tone: 'hint', cellIds }] : [];
  }, [hint, hintShown]);

  /**
   * What the board's zoom brings into view when a hint arrives: its cells, so a ring is never drawn
   * off the edge of a board somebody has zoomed into. The cells and not the rings, which land from
   * three times their size and would be measured mid-flight.
   */
  const reveal = useMemo((): Reveal | undefined => {
    const cellIds = callouts.flatMap((callout) => callout.cellIds);
    if (cellIds.length === 0) return undefined;

    return { key: hintShown, selector: cellIds.map((id) => `[data-cell-id="${id}"]`).join(', ') };
  }, [callouts, hintShown]);

  /**
   * Opens a puzzle, picking up where it was left if it has been played before.
   *
   * Leaving a puzzle is not the same as abandoning it — the challenges are there to be browsed — so
   * the board, the marks, the undo stack, the clock and the help so far all come back, from the
   * server, which is what lets a game started on one device carry on on another.
   *
   * The saved game is fetched *before* the board appears, not after: a board that showed empty and
   * then filled in would let somebody type into it in between, and the next save would write that
   * empty board over the game they came back for. A request that fails throws, and the screen that
   * offered the puzzle says so rather than opening it blank.
   *
   * `paper` is what was written on a puzzle read off paper (docs/ar-plan.md, M3): the handwritten
   * entries, which go onto the board as the player's own — over the saved game, if there is one,
   * as a single step, so Undo takes the paper's board back. The scan screen asks first which board
   * to keep when there is a game in progress; it passes `paper` only when the answer was the paper.
   *
   * `racing` is a duel the puzzle is opened as. Its board starts empty and is never a saved game: a
   * duel is only ever made on a puzzle neither player has started.
   */
  const start = useCallback(
    async (loaded: Puzzle, reviewing?: Review, together?: string | CoopGame, paper?: string, racing?: Duel) => {
      // Whatever the last puzzle still had waiting goes out first, in order, before a board of this
      // one can be read back — a game left a moment ago and opened again straight away must come
      // back as it was left.
      await saver.flush();

      // Played together: a friend's id is an invitation to make now, a game is one already going.
      // Asked before anything changes on screen, so a refusal is said by the screen that offered it.
      const shared =
        typeof together === 'string' && loaded.id && playerId
          ? await api.inviteCoop(playerId, {
              puzzleId: loaded.id,
              friendId: together,
              name: puzzleHeading(loaded),
            })
          : typeof together === 'object'
            ? together
            : null;

      // A review is not a resumption: what it shows is the finished grid, which arrives from the
      // solver a moment later, so there is no saved board to pick up and none to write. Nor is a
      // shared game, whose board is the server's and comes with it.
      const saved =
        reviewing || shared || racing || !loaded.id || !playerId
          ? null
          : resumeGame(loaded, await api.getSavedGame(playerId, loaded.id));

      // Named once, here, rather than at each of the four places that go on to show it — the
      // header, the saved game, the list of games in progress, and the game that list reopens. A
      // stored puzzle carries a label and a corpus name and usually only one of them; without this
      // a generated daily challenge is headed with sixteen characters of its content hash.
      setPuzzle({ ...loaded, name: puzzleHeading(loaded) });
      const opened = saved?.board ?? emptyBoard(loaded.values);
      const written = paper && !reviewing && !shared ? paperBoard(loaded, paper) : null;
      setSession(
        written && written.values !== opened.values
          ? { board: written, history: [...(saved?.history ?? []), opened] }
          : { board: opened, history: saved?.history ?? [] },
      );
      clock.reset(reviewing?.elapsedMs ?? saved?.elapsedMs ?? 0);
      setSelectedId(null);
      setMarksMode(false);
      setLocked(false);
      setHint(null);
      setHintsUsed(new Set(saved?.hintsUsed ?? []));
      setChecks(new Set(saved?.checks ?? []));
      setMarksFilled(saved?.marksFilled ?? false);
      setSolution(null);
      setError(null);
      setNotice(null);
      setRecord(null);
      setReplaying(null);
      setCelebrating(false);
      clearFlashes();
      setStandings(false);
      setReview(reviewing ?? null);
      setCoopGame(shared);
      setDuelGame(racing ?? null);
      setVerdictSeen(false);
    },
    [clearFlashes, clock.reset, playerId, saver],
  );

  /**
   * Challenges a friend to a duel on a puzzle, and opens it to wait for their answer. Refused by the
   * server when either of them has solved or started the puzzle — which throws, and the screen that
   * offered it says why.
   */
  const challenge = useCallback(
    async (loaded: Puzzle, friendId: string) => {
      if (!playerId || !loaded.id) throw new Error('Only a stored puzzle, played by somebody, can be a duel.');

      const made = await api.challenge(playerId, { puzzleId: loaded.id, friendId, name: puzzleHeading(loaded) });
      await start(loaded, undefined, undefined, undefined, made);
    },
    [playerId, start],
  );

  /** Opening a puzzle from a screen that offers them: alone, together, or as a duel. */
  const startChosen: StartPuzzle = useCallback(
    (loaded: Puzzle, reviewing?: Review, company?: Company) =>
      company?.kind === 'duel'
        ? challenge(loaded, company.friendId)
        : start(loaded, reviewing, company?.friendId),
    [challenge, start],
  );

  /**
   * Opens a duel from the home screen: accepting it, when it is a challenge to this player — which
   * the server refuses, and calls the duel off, when either of them has touched the puzzle since — or
   * going back to one that is waiting or running.
   */
  const openDuel = useCallback(
    async (opened: Duel) => {
      if (!playerId) return;

      const current =
        opened.state === 'invited' && opened.opponent.id === playerId
          ? await api.acceptDuel(playerId, opened.id).finally(refreshDuels)
          : opened;

      const loaded = await api.getPuzzle(opened.puzzleId).catch((err: unknown) => {
        if (err instanceof ApiError && err.status === 404) {
          return puzzleFromClues({
            id: opened.puzzleId,
            geometryId: opened.geometryId,
            values: opened.clues,
            name: opened.name,
          });
        }
        throw err;
      });

      await start(loaded, undefined, undefined, undefined, current);
    },
    [playerId, refreshDuels, start],
  );

  /** Says no to a challenge from the home screen. */
  const declineDuel = useCallback(
    async (declined: Duel) => {
      if (!playerId) return;

      try {
        await api.leaveDuel(playerId, declined.id);
      } finally {
        refreshDuels();
      }
    },
    [playerId, refreshDuels],
  );

  /**
   * Opens a game together — from the home screen, or from the list of games in progress — joining
   * it first when this player has not: saying yes to being asked, or coming back to a game they
   * left, which needs no new invitation for as long as the other is still in it.
   *
   * The puzzle is fetched from the store for its rating, which the board's header shows. A puzzle
   * the store has lost since is laid out from the clues the game copied when it was made.
   */
  const openCoop = useCallback(
    async (game: CoopGame) => {
      if (!playerId) return;

      const joined =
        togetherState(game, playerId) === 'playing' ? game : await api.joinCoop(playerId, game.id);

      const loaded = await api.getPuzzle(game.puzzleId).catch((err: unknown) => {
        if (err instanceof ApiError && err.status === 404) {
          return puzzleFromClues({
            id: game.puzzleId,
            geometryId: game.geometryId,
            values: game.clues,
            name: game.name,
          });
        }
        throw err;
      });

      await start(loaded, undefined, joined);
    },
    [playerId, start],
  );

  /**
   * The open puzzle's answer, asked of the server once and kept while the puzzle is open: null for
   * a puzzle with none.
   *
   * Held apart from {@link solution}, which is the answer *shown* — what a check has compared the
   * board against, and which every edit takes away again. Before this, every press of Check asked
   * the server the same question about the same clues, and nothing could be said — not the verdict
   * on screen, not its sound, not the fireworks at the end — until the answer came back across the
   * network. A promise rather than a value, so that a check pressed while the first request is still
   * out waits for that one instead of sending another. One that failed is forgotten, so the next
   * check asks again rather than failing for good.
   */
  const answer = useRef<Answer | null>(null);

  const answerFor = useCallback((target: Puzzle): Promise<string | null> => {
    const key = answerKey(target);

    if (answer.current?.key !== key) {
      const entry: Answer = {
        key,
        values: solver
          .solve(target.geometryId, target.values, 1)
          .then((result) => (result.solutionCount === 0 ? null : result.values)),
      };

      entry.values.then(
        (values) => {
          entry.settled = values;
        },
        () => {
          if (answer.current === entry) answer.current = null;
        },
      );
      answer.current = entry;
    }

    return answer.current.values;
  }, []);

  /**
   * Asks for the answer as soon as a puzzle opens, so it is here before the first check — and before
   * the last cell goes in, which is when it matters most: the verdict, the clock stopping and the
   * fireworks all wait on it.
   *
   * No new exposure: the solver answers anybody who sends it the clues, which is all Check ever did.
   * A failure is not reported here — nobody asked yet, and the check that does ask will try again.
   */
  useEffect(() => {
    if (puzzle) answerFor(puzzle).catch(() => undefined);
  }, [answerFor, puzzle]);

  /**
   * Fills a reviewed board with the answer.
   *
   * Asked of the solver rather than kept anywhere: a solution is derivable from the clues, and the
   * two places a board can come from here — the corpus and the copy kept beside the solve — both
   * carry the clues and neither carries the answer. It is the same request Check makes, so it works
   * for a puzzle this store no longer has.
   */
  useEffect(() => {
    if (!review || !puzzle) return;

    let live = true;

    answerFor(puzzle)
      .then((values) => {
        if (!live) return;

        if (values === null) {
          setError('This puzzle has no solution, so there is nothing to show.');
          return;
        }

        setSolution(values);
        setSession({ board: { values, marks: new Map() }, history: [] });
      })
      .catch((err: unknown) => {
        if (live) setError(err instanceof ApiError ? err.message : String(err));
      });

    return () => {
      live = false;
    };
  }, [answerFor, puzzle, review]);

  /** Leaves the review and plays the same puzzle from empty. */
  const playAgain = useCallback(() => {
    if (!puzzle) return;

    // the review is the solve on record, and stays it however this go turns out
    const onRecord = review;

    start(puzzle)
      .then(() => setReplaying(onRecord))
      .catch((err: unknown) => {
        setError(err instanceof ApiError ? err.message : String(err));
      });
  }, [puzzle, review, start]);

  /**
   * Whether the open game is one to write down: a stored puzzle, somebody playing it, and a game
   * that has started and is not over. Never a review — the board is a finished evening and the clock
   * shows what that solve took, so writing it down would file a game nobody is playing.
   */
  //
  // Nor a shared board, which is a row of its own written on every move — a copy of it among the
  // player's own games would be a second board that disagreed with the first by the next move.
  const keepable = Boolean(
    puzzle?.id && playerId && !review && !solved && !coop && !duelGame && puzzle &&
      hasStarted(puzzle, session.board, clock.elapsedMs, hintsUsed, marksFilled, checks),
  );

  /** The write that puts the open game on the server as it stands this moment. */
  const saveWrite = useCallback((): GameWrite | null => {
    if (!puzzle?.id || !playerId) return null;

    const request = toSaveRequest(
      puzzle, session.board, session.history, clock.elapsedMs, hintsUsed, checks, marksFilled);
    const puzzleId = puzzle.id;

    return ({ keepalive }) => api.saveGame(playerId, puzzleId, request, { keepalive });
  }, [checks, clock.elapsedMs, hintsUsed, marksFilled, playerId, puzzle, session]);

  /**
   * Goes back to where the puzzle was opened from, writing down where it got to on the way out.
   *
   * Leaving a duel that has been accepted is forfeiting it, so that is asked first; leaving one that
   * has not is withdrawing the challenge, which is not.
   */
  const leave = useCallback(() => {
    if (duel && isLive(duel.duel)) {
      if (duel.state !== 'invited' &&
          !window.confirm(`Leave the duel? That is a forfeit — the point goes to ${duel.rival.name}.`)) return;

      void duel.leave().then(refreshDuels);
    }

    const write = keepable ? saveWrite() : null;
    if (write) saver.schedule(write);

    setPuzzle(null);
    setReview(null);
    setStandings(false);

    // Leaving a shared board closes its stream, which is what tells the other player — and stops
    // the clock, unless they are still at it. The game itself stays, for either of them to come
    // back to.
    setCoopGame(null);
    setDuelGame(null);

    // the list is asked for again once the game has actually reached the server, so that the game
    // just left is on it
    void saver.flush().then(refreshGames);
  }, [duel, keepable, refreshDuels, refreshGames, saveWrite, saver]);

  /** Throws the progress away and lays the puzzle out fresh, clock included. */
  const restart = useCallback(() => {
    if (!puzzle) return;

    // On a shared board starting again would be wiping the other player's half with yours, and
    // their clock and their help with it. What is offered instead is emptying the cells that are
    // yours alone — one move, so Undo brings it back — and nothing else: the blocks you share are
    // as much theirs, and the clock and the help are the game's.
    if (coop) {
      const mine = [...coop.own].filter((id) => !givens.has(id));
      const anything = mine.some((id) => valueAt(board.values, id) !== null || board.marks.has(id));

      if (!anything) return;
      if (!window.confirm(
        `Clear everything in the cells only you can write in? The blocks you share with ` +
        `${coop.partner.name} stay as they are. Undo brings it back.`,
      )) return;

      setHint(null);
      setSolution(null);
      setNotice(null);
      coop.edit((current) => clearCells(current, mine));
      return;
    }

    const played = countFilled(board.values) > countFilled(puzzle.values) || board.marks.size > 0;
    if (played && !window.confirm('Start this puzzle again? What you have entered is lost.')) return;

    // Through the same queue as the saves, so a save still on its way cannot land after the
    // deletion and bring the abandoned game back.
    if (puzzle.id && playerId && !duelGame) {
      const puzzleId = puzzle.id;
      const player = playerId;

      saver.schedule(() => api.deleteGame(player, puzzleId));
      void saver.flush();
    }

    setSession({ board: emptyBoard(puzzle.values), history: [] });
    clock.reset(0);
    setSelectedId(null);
    setHint(null);

    // starting again starts again: the help the abandoned attempt needed is not help this one had
    setHintsUsed(new Set());
    setChecks(new Set());
    setMarksFilled(false);
    setSolution(null);
    setError(null);
    setNotice(null);
    setRecord(null);
    setCelebrating(false);
    clearFlashes();
  }, [board.marks, board.values, clearFlashes, clock.reset, coop, duelGame, givens, playerId, puzzle, saver]);

  /**
   * Writes the game down a moment after every change, and straight away whenever the clock stops.
   *
   * Those two between them cover every way a puzzle is left: a tap changes the board, and going
   * back, switching tab or closing the window all stop the clock. The reading is only saved when
   * it settles, so a save is not made twice a second while someone is thinking — and the saver only
   * ever has one request out, so a slow one is never overtaken by the next.
   */
  useEffect(() => {
    if (!keepable) return;

    const write = saveWrite();
    if (!write) return;

    saver.schedule(write);
    if (!clock.running) void saver.flush();
    // saveWrite changes twice a second with the clock; the value read here is current whenever one
    // of the things below changes, which is when a save is worth making
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [puzzle, review, session.board, session.history, clock.running, hintsUsed, checks, marksFilled, solved]);

  /**
   * Sends whatever is waiting as the page goes away. `keepalive` lets the request outlive the page,
   * which an ordinary one closed with the tab would not.
   *
   * And as the app itself goes, for the same reason: a save left waiting on a timer would otherwise
   * go out after everything it belongs to had been torn down — or not at all.
   */
  useEffect(() => {
    const away = () => void saver.flush(true);

    window.addEventListener('pagehide', away);

    return () => {
      window.removeEventListener('pagehide', away);
      void saver.flush();
    };
  }, [saver]);

  /**
   * Finishes the puzzle: checks a full board, and records it when it is right.
   *
   * A full board is not a solved one — it can be full and wrong — so the solution is fetched and
   * compared before anything is claimed or written down. That is the same comparison **Check**
   * makes, done without being asked, because finishing is the moment a player wants to be told.
   *
   * Recorded once per sitting, guarded by `record`: the effect watches the board, and a board that
   * is correct stays correct.
   */
  useEffect(() => {
    if (!done || !puzzle) return;

    // A review is a full, correct board by construction. Filing it would credit somebody with a
    // solve for opening their own history, and a second one every time they looked again.
    if (review) return;

    if (!solution) {
      // not asked for, so not counted as a check: finishing is when a player wants to be told
      void check(false);
      return;
    }

    if (wrongIds.size > 0 || record) return;

    // A shared board is filed by the server, for both players at once, as the last cell reaches it —
    // and the records come back with the change that finished it. See the effect below.
    if (coopGame) return;

    // Nothing to record against: a puzzle built from a value string has no identity, and nobody
    // has said who is playing. The solve still shows as solved — it just goes unwritten.
    if (!puzzle.id || !playerId) return;

    // the clock is stopped by then, so this is what it read when the last cell went in — the race's
    // clock in a duel, which is the one that stopped
    const solveMs = Math.round(duel ? duel.elapsedMs : clock.elapsedMs);
    const puzzleId = puzzle.id;

    // A save of the board on its way to being full may still be waiting, or out. Nothing more is
    // saved once the board is solved, but one that lands after the record would bring back the game
    // the record has just thrown away — so what is waiting is dropped, what is out is waited for,
    // and only then is the solve filed.
    saver.cancel();

    void saver
      .idle()
      .then(() => api.recordSolve(playerId, {
        puzzleId, elapsedMs: solveMs, hintsUsed: hintsUsed.size, marksFilled, checks: checks.size,
      }))
      .then((result) => {
        setRecord(result);

        // the server threw the restore point away with the same write, so there is none to offer
        setRestorePoint(null);
        refreshGames();
      })
      .catch((err: unknown) => {
        // A solve that could not be filed is still a solve, and the player is looking at a finished
        // board: say what happened rather than letting it look like nothing did.
        setError(err instanceof ApiError ? err.message : String(err));
      });

    // check and clock.elapsedMs are deliberately left out: the first is stable enough for this and
    // the second changes twice a second, which would re-run this on every tick
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [coopGame, done, hintsUsed, checks, marksFilled, playerId, puzzle, record, review, solution, wrongIds]);

  /**
   * A shared board's record, once the two of them have finished it: filed by the server for both
   * with the change that put the last cell in, and handed to each of them with it. Whichever of the
   * two made that move, this is the same for both.
   */
  const coopResults = coop?.results;
  useEffect(() => {
    const mine = coopResults?.find((result) => result.playerId === playerId);
    if (!mine) return;

    setRecord(mine);
    refreshGames();
  }, [coopResults, playerId, refreshGames]);

  /** Sets the display off, and takes it away again a few seconds later. */
  useEffect(() => {
    // The fireworks are for finishing one, not for looking at one that was finished.
    if (!solved || review) return;

    setCelebrating(true);
    const timer = window.setTimeout(() => setCelebrating(false), CELEBRATION_MS);

    return () => window.clearTimeout(timer);
  }, [review, solved]);

  /**
   * Applies a change to the board, pushing the previous one onto the undo stack.
   *
   * The whole board goes on the stack — values and marks together — so undo restores both. A
   * transform that changes nothing is dropped rather than recorded, which keeps a no-op tap from
   * costing an undo press.
   */
  //
  // On a shared board the change goes to the server instead, as the cells it changed — only the
  // ones this player may write in — and onto their own undo stack there.
  const coopEdit = coop?.edit;
  const edit = useCallback((transform: (current: Board) => Board) => {
    setHint(null);
    setSolution(null);
    setNotice(null);

    if (coopEdit) {
      coopEdit(transform);
      return;
    }

    setSession((current) => {
      const next = transform(current.board);
      if (next === current.board) return current;
      return { board: next, history: [...current.history, current.board] };
    });
  }, [coopEdit]);

  // A reviewed board is not editable at all: what is in it is the answer, and every route in — the
  // pad, the keyboard, Erase — asks this first.
  //
  // On a shared board, only the cells in this player's own grids — the blocks the two halves share
  // among them — and nothing once the game is over, or while this player has left it.
  const coopEditable = coop?.editable;
  const coopOwn = coop?.own;
  const coopShut = coop ? coop.over !== null || coop.iLeft : false;

  // In a duel, only once the count has run out — and still after the verdict, for whoever lost and
  // wants to finish — but not before it starts, nor on a duel that was never raced.
  const duelShut = duelGame !== null && !(duel?.canPlay ?? false);
  const editable = useCallback(
    (cellId: number | null): cellId is number =>
      cellId !== null &&
      review === null &&
      !givens.has(cellId) &&
      !duelShut &&
      (!coopEditable || (coopEditable.has(cellId) && !coopShut)),
    [coopEditable, coopShut, duelShut, givens, review],
  );

  /**
   * Entering a value, and — when the player has asked for it — the bookkeeping that follows.
   *
   * The peers are computed from the figure rather than from the grid's dimensions, because on a
   * cross puzzle a row is a row *of a grid* and two grids can share the figure's rows without
   * sharing a house. `peerIds` is where that rule lives; this only decides whether to apply it.
   *
   * One `edit`, so the value and every mark it rubbed out go onto the undo stack together. That is
   * the whole safety of the feature: a symbol entered into the wrong cell is a tap away from
   * costing a grid's worth of reasoning, and Undo has to buy all of it back in one press.
   *
   * The cell flashes as the value goes in, and so does every house the value completes — worked out
   * from the board on screen rather than inside the edit, for the reason `mark` decides its sound
   * there: an updater may be run twice, and is no place to set anything else off from.
   */
  const place = useCallback(
    (symbol: string) => {
      if (!editable(selectedId)) return;

      const peers =
        autoClearMarks.on && layout.data ? peerIds(layout.data, selectedId) : undefined;

      const after = withValue(board.values, selectedId, symbol);
      const completed = completedHouses(allHouses, board.values, after);

      // the last copy of a symbol lights every copy, the way the last cell of a house lights it
      const everyCopy = finishedSymbol(board.values, after, symbol, quota)
        ? [{ kind: 'symbol' as const, cellIds: cellsHolding(after, symbol), originId: selectedId }]
        : [];

      playSound('place');
      flash(
        { kind: 'place', cellIds: [selectedId] },
        ...completed.map((house) => ({ kind: 'house' as const, cellIds: house, originId: selectedId })),
        ...everyCopy,
      );
      edit((current) => placeValue(current, selectedId, symbol, peers));
    },
    [allHouses, autoClearMarks.on, board.values, edit, editable, flash, layout.data, quota, selectedId],
  );

  /**
   * Writes or rubs out one mark.
   *
   * The sound says which, and is decided from the board on screen rather than inside the edit: an
   * updater is not somewhere to make a noise from, since React may run one twice. A cell holding a
   * value takes no marks, and makes no sound pretending it did.
   */
  const mark = useCallback(
    (symbol: string) => {
      if (!editable(selectedId)) return;

      if (valueAt(board.values, selectedId) === null) {
        playSound(marksAt(board, selectedId).includes(symbol) ? 'markOff' : 'markOn');
      }

      edit((current) => toggleMark(current, selectedId, symbol));
    },
    [board, edit, editable, selectedId],
  );

  /** Empties the cell: its value if it has one, else its marks — and sounds like whichever it was. */
  const erase = useCallback(() => {
    if (!editable(selectedId)) return;

    if (valueAt(board.values, selectedId) !== null) playSound('erase');
    else if (board.marks.has(selectedId)) playSound('markOff');

    edit((current) => clearCell(current, selectedId));
  }, [board, edit, editable, selectedId]);

  /**
   * Entering a symbol, by whichever route: it means whatever Marks mode says.
   *
   * The pad and the keyboard share this rather than each deciding for themselves. Marks is a mode
   * of the player, not of the on-screen pad — the `M` key toggles it and the whole pad restyles to
   * show it — so a digit typed while it is on has to mean the same thing as a key tapped while it
   * is on. Shift+digit stays the keyboard's escape hatch that always means a mark.
   */
  const enterSymbol = useCallback(
    (symbol: string) => (marksMode ? mark(symbol) : place(symbol)),
    [mark, marksMode, place],
  );

  //
  // On a shared board Undo is the server's, and takes back only this player's own last move — the
  // cells of it the other player has not written over since.
  const coopUndo = coop?.undo;
  const undo = useCallback(() => {
    setHint(null);
    setSolution(null);
    setNotice(null);

    if (coopUndo) {
      coopUndo();
      return;
    }

    setSession((current) => {
      const previous = current.history.at(-1);
      if (previous === undefined) return current;
      return { board: previous, history: current.history.slice(0, -1) };
    });
  }, [coopUndo]);

  /**
   * Counts help towards this attempt: on a shared board towards the game, which both records carry,
   * and otherwise towards this player's own sets.
   */
  const coopHelp = coop?.help;
  const hadHelp = useCallback(
    (request: { hintKey?: string; checkKey?: string; marksFilled?: boolean }) => {
      if (coopHelp) {
        coopHelp(request);
        return;
      }

      const { hintKey, checkKey } = request;
      if (hintKey) setHintsUsed((used) => (used.has(hintKey) ? used : new Set(used).add(hintKey)));
      if (checkKey) setChecks((seen) => (seen.has(checkKey) ? seen : new Set(seen).add(checkKey)));
      if (request.marksFilled) setMarksFilled(true);
    },
    [coopHelp],
  );

  /**
   * Fills marks from the engine's candidates, for the selected cell or the whole grid.
   *
   * The candidates are recomputed from the board as it stands, not from the puzzle as it was
   * served, so they account for everything entered so far. This is the one place the player leans
   * on the solver: the bookkeeping half of marks is mechanical, and the engine already does
   * it. The whole fill is one edit, so one undo takes it back.
   */
  const fillMarks = useCallback(
    async (scope: 'cell' | 'all') => {
      if (!puzzle) return;
      if (scope === 'cell' && !editable(selectedId)) return;

      setError(null);
      try {
        const candidates = await solver.candidates(puzzle.geometryId, board.values);

        // `editable` rather than only the clues: on a shared board it is this player's half that is
        // filled, and the other player's marks are theirs to write. Of the blocks the two share, a
        // whole-grid fill takes only the cells nobody has marked yet — the other player may already
        // have filled those and worked their marks down since.
        const entries = candidates
          .map((symbols, id) => ({ id, symbols }))
          .filter((cell) => valueAt(board.values, cell.id) === null && editable(cell.id))
          .filter((cell) => scope === 'all' || cell.id === selectedId)
          .filter((cell) => scope === 'cell' || !coopOwn || coopOwn.has(cell.id) || !board.marks.has(cell.id))
          .map((cell) => [cell.id, cell.symbols] as const);

        if (entries.length > 0) {
          edit((current) => setManyMarks(current, entries));

          // Any app-driven fill, not only the button's. The keyboard shortcut does the identical
          // thing, and a flag the shortcut could sidestep would be a record that quietly lied.
          hadHelp({ marksFilled: true });
        }
      } catch (err) {
        setError(err instanceof ApiError ? err.message : String(err));
      }
    },
    [board.marks, board.values, coopOwn, edit, editable, hadHelp, puzzle, selectedId],
  );

  /**
   * Whether there is somewhere to keep a restore point: a stored puzzle, and somebody playing it.
   *
   * The point is a row on the server keyed by both, so a board built from a value string has
   * nothing to file it under, and choosing "Nobody" leaves nobody for it to belong to.
   *
   * And never a shared board. Going back to a board one player put aside would put it back over
   * whatever the other has done since, which is the one thing a shared board must not do.
   */
  //
  // Nor a duel's, where it is one of the things a race does not offer.
  const canKeep = Boolean(puzzle?.id) && playerId !== null && !coopGame && !duelGame;

  /**
   * Asks whether this player put a board aside on this puzzle, so Restore can be switched off when
   * there is nothing to go back to — or, saved on another device, on when there is.
   */
  useEffect(() => {
    setRestorePoint(undefined);
    if (!puzzle?.id || !playerId || review || coopGame || duelGame) return;

    let live = true;

    api
      .getRestorePoint(playerId, puzzle.id)
      .then((point) => {
        if (live) setRestorePoint(point);
      })
      // Left unknown rather than reported: Restore stays on, and pressing it asks again. An error
      // on the status line for a question nobody asked would be noise.
      .catch(() => undefined);

    return () => {
      live = false;
    };
  }, [coopGame, duelGame, playerId, puzzle, review]);

  /**
   * Puts the board aside — every value and every mark — to come back to with Restore.
   *
   * Kept by the server, like the game in progress, but apart from it: the game is written down on
   * every change, and this is a board the player chose to keep, which Restore goes back to however
   * far the game has moved on since. One per puzzle, so saving again replaces it; nothing is asked
   * first, because saving is the move somebody makes just before a guess and a question there is
   * in the way.
   */
  const keepRestorePoint = useCallback(async () => {
    if (!puzzle?.id || !playerId) return;

    setError(null);
    try {
      const kept = await api.saveRestorePoint(playerId, puzzle.id, {
        values: board.values,
        marks: marksPerCell(board),
      });

      setRestorePoint(kept);

      // Short, because it shares a phone-width line with the rating. The question Restore asks
      // says when it was saved and how full it was, which is the moment that matters.
      setNotice('Restore point saved.');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  }, [board, playerId, puzzle]);

  /**
   * Goes back to the board that was put aside, once the player has said yes.
   *
   * **One `edit`, so it is on the undo stack like any other move**: Undo straight afterwards brings
   * back the board that was replaced, and that is what makes going back safe to try. Only the board
   * moves. The clock, the hints and the marks-filled flag stay as they are, because returning to an
   * earlier board does not give back the time or the help spent since — the same reason undoing a
   * fill does not clear the flag.
   *
   * Asked of the server again rather than taken from what was read on opening, since a newer one
   * may have been saved on another device in the meantime.
   */
  const restore = useCallback(async () => {
    if (!puzzle?.id || !playerId) return;

    setError(null);
    setNotice(null);
    try {
      const point = await api.getRestorePoint(playerId, puzzle.id);
      setRestorePoint(point);

      if (!point) {
        setError('Nothing saved to go back to.');
        return;
      }

      const saved = boardFromCells(point.values, point.marks);

      // checked rather than trusted, the way a saved game is: putting a board that is not of this
      // puzzle onto it would be worse than refusing
      const fits = saved.values.length === puzzle.values.length &&
        [...givens].every((id) => valueAt(saved.values, id) === valueAt(puzzle.values, id));

      if (!fits) {
        setError('The restore point does not fit this puzzle.');
        return;
      }

      // nothing to go back to, and a confirmation for a no-op would be a question with no answer
      if (sameBoard(saved, board)) {
        setNotice('Already the saved board.');
        return;
      }

      const when = describeSaved(point.savedAt);
      const question =
        `Go back to the board you saved ${when}, with ${countFilled(point.values)} of ${total} ` +
        'cells filled? Undo brings this one back.';

      if (!window.confirm(question)) return;

      edit(() => saved);
      setNotice('Back to the saved board.');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  }, [board, edit, givens, playerId, puzzle, total]);

  // Physical keyboards still work, which matters on a tablet with a case and on the desktop.
  // Arrow keys move the selection; on a phone, tapping a cell remains the way to get there.
  useGridKeyboard({
    layout: layout.data,
    selectedId,
    onSelect: setSelectedId,
    onPlace: enterSymbol,
    onErase: erase,
    onToggleMark: mark,
    onToggleMarksMode: useCallback(() => setMarksMode((on) => !on), []),
    onFillMarks: useCallback((scope: 'cell' | 'all') => void fillMarks(scope), [fillMarks]),
    // Locking is meant to stop every way of typing into the board, not only the touch keys a pinch
    // can land on — a physical keyboard reaches the same cells and would otherwise defeat the lock.
    enabled: puzzle !== null && !locked,
  });

  const askHint = async () => {
    if (!puzzle || duelGame) return;
    setError(null);
    setNotice(null);
    try {
      const [found, catalogue] = await Promise.all([
        // The marks go with the values: without them the solver re-derives every candidate and
        // offers eliminations made long ago. The clues are what it checks both against first.
        solver.hint({
          geometryId: puzzle.geometryId,
          values: board.values,
          clues: puzzle.values,
          marks: marksPerCell(board),
        }),
        strategies ? Promise.resolve(strategies) : api.getStrategies(),
      ]);
      setStrategies(catalogue);
      setHint(found);
      setHintShown((count) => count + 1);

      // the set is what makes this "how much help did it take" rather than "how often was the
      // button pressed": the same hint twice is being told the same thing twice
      if (found) hadHelp({ hintKey: hintKey(found) });

      if (!found) setError('No technique applies here.');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  /**
   * Compares the board with the answer.
   *
   * `asked` is whether the player pressed Check, and only then is it counted as help: the app checks
   * a full board on its own, and finishing a puzzle is not asking for anything. A board with nothing
   * entered on it is not counted either — "everything so far is correct" about the clues alone tells
   * nobody anything.
   *
   * The verdict is heard as well as read: a chime when nothing is wrong, two falling notes when
   * something is. The check the app makes by itself on a full board only ever says the second —
   * when the board is right the fireworks are the answer, and they have a sound of their own.
   *
   * And seen: the board flashes green or red with the sound, and on exactly the same terms, so the
   * two can never tell a player different things.
   */
  const check = async (asked = true) => {
    if (!puzzle || (asked && duelGame)) return;

    if (asked && countFilled(board.values) > countFilled(puzzle.values)) {
      hadHelp({ checkKey: checkKey(board.values) });
    }

    // Against the puzzle's own solution rather than the board's consistency: a board can be
    // perfectly consistent and still be on the way to a contradiction.
    const judge = (values: string | null) => {
      setError(null);
      setNotice(null);

      if (values === null) {
        setError('This puzzle has no solution.');
        return;
      }

      const right = wrongCells(board.values, values, givens).size === 0;
      if (!right) {
        playSound('fail');
        flash({ kind: 'wrong' });
      } else if (asked) {
        playSound('success');
        flash({ kind: 'right' });
      }

      setSolution(values);
    };

    // Usually the answer is already here, fetched as the puzzle opened, and then the verdict is
    // given without waiting for anything — not even a microtask. Awaiting a promise that has already
    // settled still lets the board be redrawn first, and the sound waited out a render of the whole
    // screen: twelve milliseconds, measured.
    const known = answer.current?.key === answerKey(puzzle) ? answer.current.settled : undefined;
    if (known !== undefined) {
      judge(known);
      return;
    }

    setChecking(true);
    setError(null);
    setNotice(null);
    try {
      judge(await answerFor(puzzle));
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setChecking(false);
    }
  };

  const onSelect = useCallback((cell: DrawableCell) => setSelectedId(cell.id), []);

  const hintSlug = strategies?.find((s) => s.name === hint?.step?.strategy)?.slug;

  if (identity.loading) {
    return (
      <div className="app">
        <div className="scroll">
          <p className="muted pad-in">Loading…</p>
        </div>
      </div>
    );
  }

  // A host that cannot be reached at all, which is a different thing from one that does not know
  // this browser. Saying so beats a sign-in screen that would fail the moment it was used.
  if (identity.error) {
    return (
      <div className="app">
        <div className="scroll">
          <p className="banner error">{identity.error}</p>
        </div>
      </div>
    );
  }

  if (mode === 'code' && !me) {
    return <SignIn theme={theme} onSignedIn={setSignedIn} />;
  }

  /**
   * The offer to take a new version.
   *
   * Pinned over the bottom of the screen rather than pushed into the layout, so it costs no height
   * and no screen has to know about it. Not shown while a puzzle is open: the bottom of that screen
   * is five actions deep, and a puzzle is not a thing to interrupt for this. Leaving the puzzle is
   * what brings it back — and by then reloading is free, so more often than not the app will have
   * taken the new version by itself before anybody reads this.
   */
  const updateBanner = update.state === 'ready' && (
    <div className="updatebar" role="status">
      <span>A new version is ready.</span>
      <button className="link" onClick={update.apply}>
        Update now
      </button>
    </div>
  );

  // Before the board, and it is the only route that is: this is what the "why?" beside a hint
  // follows, and going back from it has to find the puzzle exactly as it was left.
  if (route[0] === 'learn') {
    return (
      <>
        {route[1]
          ? <Technique slug={route[1]} playerName={playerName} colors={colors} />
          : <Learn playerName={playerName} />}
        {updateBanner}
      </>
    );
  }

  // Beside `learn` for the same reason: the technique page links here, and that page can be
  // reached from the middle of a puzzle that has to be there again afterwards.
  if (route[0] === 'practice') {
    return (
      <>
        {route[1] ? (
          <Drill
            slug={route[1]}
            playerName={playerName}
            practice={practice}
            known={known}
            colors={colors}
          />
        ) : (
          <Practice playerName={playerName} progress={practice.progress} known={known} />
        )}
        {updateBanner}
      </>
    );
  }

  // Beside `learn` for the same reason: it is opened from the board, its rows lead to `learn`, and
  // the puzzle has to be there as it was afterwards.
  if (route[0] === 'path' && route[1]) {
    return (
      <>
        <SolutionPath
          puzzleId={route[1]}
          open={puzzle?.id === route[1] ? puzzle : null}
          back={underneath.current}
          playerName={playerName}
        />
        {updateBanner}
      </>
    );
  }

  if (!puzzle) {
    return (
      <>
        {renderScreen()}
        {updateBanner}
      </>
    );
  }

  const status = describeStatus();

  /**
   * The solve whose stars and points the board shows: the one on record once there is one — just
   * filed, being looked back on, or being played again — and otherwise this attempt, with the help
   * it has had so far. Only for a solve that can be recorded, and only once the shape is known: a
   * figure that counted as one 9x9 until the layout came would be a number that jumped.
   */
  const onRecord: Help | null = record ?? review ?? replaying;
  const stake =
    puzzle.id && playerId && layout.data
      ? {
          solve: {
            ...(onRecord ?? help),
            rating: puzzle.rating,
          },
          shape: layout.data.geometry.summary,
          settled: onRecord !== null,
        }
      : null;

  /**
   * Whichever screen the route names, or the home screen.
   *
   * Reached only when no puzzle is open, which is what makes the board something other than a
   * route: opening one from the daily challenge and leaving it again comes back here, and the
   * route still says `daily`, so that is the screen that appears.
   */
  function renderScreen() {
    switch (route[0]) {
      case 'progress':
        return (
          <Progress
            playerName={playerName}
            playerId={playerId}
            games={games.data}
            gamesError={games.error}
            together={together.data}
            onStart={startChosen}
            onOpenTogether={openCoop}
            onChanged={refreshGames}
            onTogetherChanged={refreshTogether}
          />
        );
      case 'friends':
        return <Friends playerName={playerName} playerId={playerId} />;
      // The central leaderboard, and the one place to see what friends have solved: `leaderboard`
      // for the standings, `leaderboard/solves` for the list, `leaderboard/solves/<who>` for the
      // list with one friend — or `to-beat` — picked out, which is where a friend's row leads.
      case 'leaderboard':
        return (
          <CentralLeaderboard
            playerName={playerName}
            playerId={playerId}
            collections={collections.data ?? null}
            tab={route[1] ?? null}
            who={route[2] ?? null}
            duels={duels.data ?? null}
            onStart={startChosen}
          />
        );
      case 'daily':
        return (
          <Daily
            collections={collections.data ?? null}
            playerName={playerName}
            playerId={playerId}
            onStart={startChosen}
          />
        );
      // The two dated series are one screen. Which one it is comes from the route, and everything
      // that differs between them — what a period is called, how its labels are spelled and
      // ordered — travels in the descriptor rather than in a second copy of the file.
      case 'weekly':
      case 'monthly':
        return (
          <Series
            series={route[0] === 'monthly' ? MONTHLY : WEEKLY}
            collections={collections.data ?? null}
            playerName={playerName}
            playerId={playerId}
            period={route[1] ?? null}
            variant={route[2] ?? null}
            inProgress={inProgress}
            onStart={startChosen}
          />
        );
      case 'surprise':
        return (
          <Surprise
            collections={collections.data ?? null}
            playerName={playerName}
            playerId={playerId}
            shape={route[1] ?? null}
            inProgress={inProgress}
            onStart={startChosen}
          />
        );
      case 'settings':
        // The one screen behind a setting rather than beside it: forty techniques is a page, not a
        // row, and the list is long enough that going back to Settings has to mean something.
        return route[1] === 'techniques' ? (
          <Techniques playerName={playerName} known={known} />
        ) : (
          <Settings
            theme={theme}
            playerName={playerName}
            autoClearMarks={autoClearMarks}
            soundEffects={soundEffects}
            known={known}
            update={update}
          />
        );
      case 'stats':
        return <Stats playerName={playerName} playerId={playerId} />;
      case 'scan':
        return (
          <Suspense fallback={null}>
            <Scan
              playerName={playerName}
              playerId={playerId}
              debug={route[1] === 'debug'}
              onStart={start}
              onStartFromPaper={(puzzle, entries) => start(puzzle, undefined, undefined, entries)}
            />
          </Suspense>
        );
      // `cube` for the planes view, `cube/space` for the Space view. Its links go back here. It
      // makes its own sounds, so this app's are kept out of it (`installButtonSounds`).
      case 'cube':
        return (
          <div data-sound="own">
            <Suspense fallback={null}>
              <CubeLab view={route[1] === 'space' ? 'space' : 'planes'} theme={theme} links={CUBE_LINKS} />
            </Suspense>
          </div>
        );
      case 'scan-lab':
        return (
          <Suspense fallback={null}>
            <ScanLab playerName={playerName} />
          </Suspense>
        );
      case 'account':
        return (
          <Account
            players={players.data ?? []}
            playerId={playerId}
            onChoosePlayer={choose}
            signedInAs={me}
            onSignOut={signOut}
          />
        );
      default:
        return (
          <Home
            playerName={playerName}
            playerId={playerId}
            saved={games.data ?? []}
            together={together.data ?? []}
            duels={duels.data ?? []}
            waiting={friends.data?.incoming ?? []}
            onOpenTogether={openCoop}
            onOpenDuel={openDuel}
            onDeclineDuel={declineDuel}
          />
        );
    }
  }

  /**
   * The message shown above the board — an error, the hint's technique, or how the check went.
   *
   * Its line is always rendered at a fixed height, empty or not: a message that pushed into the
   * flow would shrink the board and resize the whole puzzle. The puzzle's difficulty shares that
   * line, and is not part of this: it is a standing fact about the puzzle rather than something
   * that just happened.
   *
   * `takeover` gives a message the whole line, over the difficulty and the offers beside it. A
   * hint's is the one that gets it: it is what the player just asked for, it goes with the next
   * move, and squeezed in beside the tags a technique's name came out as its first word.
   */
  function describeStatus(): { tone: 'error' | 'good'; text: string; takeover?: boolean } | null {
    if (error) return { tone: 'error', text: error };
    if (coop?.error) return { tone: 'error', text: coop.error };
    if (duel?.error) return { tone: 'error', text: duel.error };

    // The one way a shared game ends unsolved: both of them have left it. Said in place of anything
    // else, because nothing typed into this board goes anywhere any more.
    if (coop?.over === 'ended') {
      return {
        tone: 'error',
        text: coop.endedBy === coop.partner.id
          ? `${coop.partner.name} has left as well, so this game is over.`
          : 'This game is over — it is no longer there to play.',
      };
    }

    // Left on another device while this board stayed open. Going back and opening it again from
    // the home screen rejoins it.
    if (coop?.iLeft) {
      return { tone: 'error', text: 'You left this game. Open it again from the home screen to rejoin.' };
    }

    // Before anything that just happened: the board is still playable, but leaving it now would lose
    // what has been entered since the last save that went through.
    if (saveFailed && !review && !solved && !coop) {
      return { tone: 'error', text: 'Not saved — the server could not be reached. Trying again on the next change.' };
    }

    // What this board is: a solve that already happened, and what it cost. Said on the line that
    // would otherwise report a check, because in a review there is nothing to check.
    if (review) {
      return {
        tone: 'good',
        text: solution
          ? `Solved in ${formatDuration(review.elapsedMs)} with ${describeHelp(review)}.`
          : 'Filling in how it came out…',
      };
    }
    if (hint) {
      const wrong = hint.wrongValues.length;
      if (wrong > 0) {
        return {
          tone: 'error',
          text: wrong === 1 ? 'The highlighted value is wrong.' : `${wrong} highlighted values are wrong.`,
          takeover: true,
        };
      }

      // the cell and not the symbol: the mark that is missing is the answer
      const missing = hint.missingCandidates.length;
      if (missing > 0) {
        return {
          tone: 'error',
          text: missing === 1
            ? 'The highlighted cell’s marks have lost its answer.'
            : `${missing} highlighted cells’ marks have lost their answer.`,
          takeover: true,
        };
      }

      if (hint.step) return { tone: 'good', text: hint.step.strategy, takeover: true };
    }
    if (notice) return { tone: 'good', text: notice };
    if (!solution) return null;

    // which cells is the Check a duel does not offer
    if (wrongIds.size > 0 && duelGame) {
      return { tone: 'error', text: 'Full, but not right — something is wrong somewhere.' };
    }

    if (wrongIds.size > 0) {
      const singular = wrongIds.size === 1;
      return {
        tone: 'error',
        text: `${wrongIds.size} cell${singular ? '' : 's'} ${singular ? 'is' : 'are'} wrong.`,
      };
    }

    if (!done) return { tone: 'good', text: 'Everything so far is correct.' };

    // What was written down, when there was somewhere to write it. A record that says nothing about
    // the help would be the interesting half left out, so it is named whenever there was any.
    //
    // The record is the *first* solve, so on a puzzle somebody has finished before this is not the
    // run that just ended — and saying so is better than reporting a time that was not this one.
    // Filed for both of them by the server, the whole solve each.
    if (record && coop) {
      return {
        tone: 'good',
        text: record.collaborative
          ? `Solved together in ${formatDuration(record.elapsedMs)} with ${describeHelp(record)} ` +
            `— recorded for you and ${coop.partner.name}.`
          : `Solved together — your first solve, ${formatDuration(record.elapsedMs)} on your own, ` +
            'is the one on record.',
      };
    }

    if (record) {
      return {
        tone: 'good',
        text: record.solves > 1
          ? `Solved again — your first solve, ${formatDuration(record.elapsedMs)} with ` +
            `${describeHelp(record)}, is the one on record.`
          : `Solved in ${formatDuration(record.elapsedMs)} with ${describeHelp(record)} ` +
            `— recorded for ${playerName}.`,
      };
    }

    return { tone: 'good', text: 'Solved — every cell is correct.' };
  }

  /**
   * The board as it stands, as an A4 PDF to print — clues and entries, never the marks, in
   * colours when the screen is showing colours. Headed with the name, today's date and the
   * difficulty, since a sheet on a table has nothing else to say what it is.
   */
  const printBoard = () => {
    if (!layout.data) return;

    const today = new Date().toLocaleDateString(undefined, {
      day: 'numeric',
      month: 'long',
      year: 'numeric',
    });

    savePdf(
      puzzlePdf({
        layout: layout.data,
        values: board.values,
        givens,
        colorMode: showColors,
        name: puzzle.name,
        details: [today, rating?.text],
      }),
      pdfFileName(puzzle.name),
    );
  };

  return (
    <div className="app game">
      {celebrating && <Fireworks />}

      <header className="bar">
        <button className="icon ghost" aria-label="Back" onClick={leave}>
          <BackIcon size={20} />
        </button>
        <span className="title">{puzzle.name}</span>
        <HostTag />
        {/* A stopped clock on a finished board is a result, not a pause, and is not greyed out
            like one. */}
        <span
          className={
            (coop ? coop.status.running : duel ? duel.state === 'playing' || duel.state === 'over' : clock.running) ||
            finished || review ? 'clock' : 'clock paused'
          }
          role="timer"
          title={
            finished || review
              ? 'The time this solve took.'
              : coop
                ? 'Time the two of you have spent on it. It runs while either of you has the board ' +
                  'open, and stops when the last cell goes in.'
                : clock.running
                  ? 'Time on this puzzle. It stops when you leave, and when the last cell goes in.'
                  : 'Paused — this window is not the one in front.'
          }
        >
          {formatDuration(elapsedMs)}
        </span>
        {/* in a duel the two bars below say this, and the other player's beside it */}
        {!duel && (
          <span className="progress">
            {filled}/{total}
          </span>
        )}
        {colorable && <ColorToggle colors={colors} />}

        <button
          className="icon ghost"
          aria-label="Print"
          title="Download this board as a PDF to print: clues and entries, no marks."
          onClick={printBoard}
          disabled={!layout.data}
        >
          <PrintIcon size={20} />
        </button>

        {/* Only where there is a pad and a row of actions to lock — gone in a review, the same as
            they are. Up here rather than beside them: the point is a button a pinching hand cannot
            reach by accident, and the header is where a thumb spreading toward the board is not. */}
        {!review && (
          <button
            className={locked ? 'icon active' : 'icon ghost'}
            aria-pressed={locked}
            aria-label={locked ? 'Unlock the keys' : 'Lock the keys'}
            title={
              locked
                ? 'The pad and the actions below are locked — unlock to use them again.'
                : 'Lock the pad and the actions below, so panning and zooming the board cannot ' +
                  'press one by accident.'
            }
            onClick={() => setLocked((on) => !on)}
          >
            <LockIcon open={!locked} size={20} />
          </button>
        )}
      </header>

      {duel && <DuelBars duel={duel} myFilled={ownFilled(board.values, puzzle.values)} />}

      <div
        className={
          status ? `statusline ${status.tone}${status.takeover ? ' takeover' : ''}` : 'statusline'
        }
      >
        <span className="statusmsg" role="status" aria-live="polite" title={status?.text}>
          {hint?.step && !error ? (
            <>
              <span title={hintPattern ? hint.note ?? undefined : undefined}>{hint.step.strategy}</span>
              {hint.pattern && (
                <button
                  className="link why"
                  aria-pressed={hintPattern !== null}
                  data-sound="click"
                  title={hintPattern ? 'Back to the cells alone' : 'Show the whole pattern on the board'}
                  onClick={() => setHintMore(hintPattern ? null : hintShown)}
                >
                  {hintPattern ? 'less' : 'more…'}
                </button>
              )}
              {hintSlug && (
                <button className="link why" onClick={() => navigate(`learn/${hintSlug}`)}>
                  why?
                </button>
              )}
            </>
          ) : (
            status?.text
          )}
        </span>

        {/*
          The offer to do the bookkeeping, on the line that exists for things that come and go.

          Here rather than in the row of actions below, which the stylesheet already describes as
          tight enough that five labels only just cross a phone. It belongs here anyway: it is
          available at the start of a puzzle and gone for good once there is a mark on the board,
          which is the same shape as everything else this line carries.
        */}
        {/* How the reader and their friends did on this one, once there is a time of theirs to put
            beside the others: a finished board that has been recorded, or a solve being looked
            back on. Before then it would be a list of other people's times to race. */}
        {puzzle.id && playerId && (record || review) && (
          <button
            className="fillmarks"
            onClick={() => setStandings(true)}
            title="How you and your friends did on this puzzle, quickest first solve first."
          >
            Leaderboard
          </button>
        )}

        {canFillMarks && (
          <button
            className="fillmarks"
            onClick={() => void fillMarks('all')}
            title={
              'Write out, in every empty cell, the symbols its row, column and block have not used ' +
              'yet. One undo takes it back. Recorded with the solve, the way hints are.'
            }
          >
            Fill marks
          </button>
        )}

        {/*
          Only when it is true. A mark that appeared on every puzzle, reading "within reach" or
          "not within reach", would be a column rather than a signal — and the interesting half is
          the one that says you can finish this without learning anything new.
        */}
        {withinReach && (
          <span
            className="tag good reach"
            title={
              `Every technique the measured solve used is one you have ticked: ` +
              `${techniquesUsed.join(', ')}. There may be other ways through it.`
            }
          >
            <TickIcon size={13} />
            Within reach
          </span>
        )}

        {/* Who this board is shared with, and whether they are at it right now: the dot is lit
            while they have it open. On this line rather than in the header, which on a phone has
            nothing to spare — and while they have not said yes, the chip says so itself, because a
            message beside it would be the first thing a full line squeezes out. */}
        {coop && (
          <span
            className={coop.partnerHere ? 'tag partner here' : 'tag partner'}
            title={
              `Playing together with ${coop.partner.name}. ` +
              (coop.partnerLeft
                ? 'They have left the game. It goes on, and they can come back to it while you are in it.'
                : !coop.status.accepted
                  ? coop.isHost
                    ? 'They have not joined yet.'
                    : ''
                  : coop.partnerHere
                    ? 'They have the board open right now.'
                    : 'They are away from the board.') +
              ' The grey cells are theirs to fill; the rest are yours, and the shaded blocks you share.'
            }
          >
            <span className="partner-dot" aria-hidden="true" />
            {coop.partner.name}
            {coop.partnerLeft ? ' · left' : !coop.status.accepted && coop.isHost && ' · invited'}
          </span>
        )}

        {/* What finishing is worth, beside the difficulty it is partly made of. */}
        {stake && <Stake {...stake} />}

        {/* Pinned to the right of the same line rather than put in the header: on a phone the
            header is already a back button, a name, a clock, a count and a toggle, and the one of
            those with nothing to spare is the name. */}
        {/* A button wherever the puzzle has an id: the difficulty is what the solution path
            explains, so it is the door to it. A puzzle with no rating at all still has a path —
            the solver works it out — so it gets the door without the difficulty. */}
        {!rating && puzzle.id && (
          <button
            className="tag rating path-door"
            data-sound="click"
            title="The techniques a solve of this puzzle uses, and how often."
            onClick={() => navigate(`path/${puzzle.id}`)}
          >
            Solution path
          </button>
        )}
        {rating && (
          <RatingDoor
            to={puzzle.id ? `path/${puzzle.id}` : null}
            className={
              rating.claimed ? 'tag rating claimed' : rating.stale ? 'tag rating stale' : 'tag rating'
            }
            title={
              (score === null || effort === null
                ? rating.title
                : `${rating.title}. Total score ${score} — every deduction of that solve added up. ` +
                  `Effort ${effort.toFixed(1)} — what an average move cost. The total grows with the ` +
                  `board; the effort does not, so it compares one shape against another.`) +
              (puzzle.id ? ' Tap for the solution path.' : '')
            }
          >
            {rating.text}
            {score !== null && <span className="score">{score}</span>}
            {effort !== null && (
              <span className="score effort">
                {effort.toFixed(1)}
                <span className="per">/move</span>
              </span>
            )}
          </RatingDoor>
        )}
      </div>

      <main className="board">
        {/* Covering the board until the start, and the verdict over it once there is one — until it
            is put away, to look at the board or, having lost, to finish it. */}
        {duel && !(duel.state === 'over' && verdictSeen) && (
          <DuelOverlay duel={duel} onLeave={leave} onDismiss={() => setVerdictSeen(true)} />
        )}
        {layout.loading && <p className="muted">Loading…</p>}
        {layout.data && (
          // Zoomed and panned on its own, because the browser's own pinch takes the pad and the
          // actions with it — see BoardZoom. Reset per puzzle: a new board opens whole.
          <BoardZoom resetOn={puzzle.id ?? puzzle.values} reveal={reveal}>
            <SudokuGrid
              layout={layout.data}
              values={board.values}
              givens={givens}
              marks={board.marks}
              tones={tones}
              cellRoles={hintPattern?.cellRoles}
              candidateRoles={hintPattern?.candidateRoles}
              bands={hintPattern?.bands}
              links={hintPattern?.links}
              dimmed={hintPattern?.dimmed}
              flashes={flashes}
              callouts={callouts}
              selectedId={selectedId}
              colorMode={colors.on}
              onSelect={onSelect}
            />
          </BoardZoom>
        )}
      </main>

      {/* Neither the pad nor the actions belong on a board nobody can change. A row of dead keys
          would say "you may not" where showing nothing says "there is nothing to do here". */}
      {standings && puzzle.id && playerId && (
        <Leaderboard
          puzzleId={puzzle.id}
          playerId={playerId}
          onClose={() => setStandings(false)}
        />
      )}

      {review ? (
        <footer className="bar actions">
          <button onClick={playAgain} title="Clear the board and play this one again">
            Play again
          </button>
        </footer>
      ) : (
      <>
      <div className={marksMode ? 'pad marking' : 'pad'}>
        {symbols.map((symbol) => (
          <PadButton
            key={symbol}
            symbol={symbol}
            color={padColors?.get(symbol)}
            done={quota > 0 && countSymbol(board.values, symbol) >= quota}
            disabled={locked || !editable(selectedId)}
            onPress={enterSymbol}
          />
        ))}
        {/* Erase, and the restore point's two buttons beside it. In the pad's last row rather than
            the row of actions below, which has no room for two more labels across a phone; Erase
            had the whole of this one to itself.

            Not on a shared board, where Erase has the row to itself again: going back to a board
            one of the two put aside would put it back over the other's work. */}
        <div className="padrow">
          {/* sounds like what it rubbed out, a value or marks, which `erase` knows and a click
              does not */}
          <button onClick={erase} disabled={locked || !editable(selectedId)} data-sound="none">
            Erase
          </button>
          {!coop && !duelGame && (
            <>
              <button
                onClick={() => void keepRestorePoint()}
                disabled={locked || !canKeep || solved}
                title={
                  canKeep
                    ? 'Keep the board as it is now, values and marks, to come back to with Restore. ' +
                      'Saving again replaces it.'
                    : 'Only a stored puzzle, played by somebody, has somewhere to keep a restore point.'
                }
              >
                Save point
              </button>
              <button
                onClick={() => void restore()}
                disabled={locked || !canKeep || solved || restorePoint === null}
                title={
                  !canKeep
                    ? 'Only a stored puzzle, played by somebody, has somewhere to keep a restore point.'
                    : restorePoint === null
                      ? 'Nothing saved on this puzzle yet — Save point keeps the board to come back to.'
                      : restorePoint
                        ? `Go back to the board saved ${describeSaved(restorePoint.savedAt)}. ` +
                          'Undo takes it back.'
                        : 'Go back to the saved board. Undo takes it back.'
                }
              >
                Restore
              </button>
            </>
          )}
        </div>
      </div>

      <footer className="bar actions">
        <button
          className={marksMode ? 'active' : undefined}
          aria-pressed={marksMode}
          onClick={() => setMarksMode((on) => !on)}
          disabled={locked}
          title="Write marks instead of values (M). Shift+digit writes a single mark."
        >
          Marks
        </button>
        <button
          onClick={undo}
          disabled={locked || (coop ? !coop.canUndo : session.history.length === 0)}
          title={coop ? `Take back your own last move. What ${coop.partner.name} has done stays.` : undefined}
        >
          Undo
        </button>
        <button
          onClick={() => void askHint()}
          disabled={locked || duelGame !== null}
          title={duelGame ? 'No hints in a duel.' : undefined}
        >
          Hint
        </button>
        {/* no click: the verdict is its sound, once the server has given it */}
        <button
          onClick={() => void check()}
          disabled={locked || checking || duelGame !== null}
          title={duelGame ? 'No checks in a duel. A full board is judged by itself.' : undefined}
          data-sound="none"
        >
          {checking ? 'Check…' : 'Check'}
        </button>
        {/* On a shared board starting again is not one player's to do: what is offered is emptying
            the cells that are yours alone. */}
        <button
          onClick={restart}
          disabled={locked || coopShut}
          title={
            coop
              ? `Empty the cells only you can write in. The blocks you share with ${coop.partner.name} ` +
                'stay, and so do the clock and the help. Undo brings it back.'
              : 'Clear the board and start this puzzle again'
          }
        >
          {coop ? 'Clear' : 'Restart'}
        </button>
      </footer>
      </>
      )}
    </div>
  );
}

/**
 * The difficulty on the board's status line: a button to the solution path when there is a puzzle
 * id to open it by, and the plain tag it always was when there is not.
 */
function RatingDoor({
  to,
  className,
  title,
  children,
}: {
  to: string | null;
  className: string;
  title: string;
  children: React.ReactNode;
}) {
  return to ? (
    <button className={`${className} path-door`} data-sound="click" title={title} onClick={() => navigate(to)}>
      {children}
    </button>
  ) : (
    <span className={className} title={title}>
      {children}
    </span>
  );
}
