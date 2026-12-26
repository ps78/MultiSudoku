/**
 * The wire contracts, mirroring `SudokuLib.Api.Contracts` one for one.
 *
 * These are hand-written rather than generated. The C# records are the source of truth; if you
 * change one, change the matching type here. The `Dto` suffix is dropped because in TypeScript
 * these are simply the domain types.
 */

/** A 0-based position in a puzzle's shared coordinate space. */
export interface Point {
  row: number;
  col: number;
}

/**
 * Which family a geometry belongs to. `composed` is a shape somebody laid out in the shape editor,
 * which is also what makes it the only kind a client may offer to delete.
 */
export type GeometryKind = 'standard' | 'cross5' | 'composed';

export interface GeometrySummary {
  id: string;
  name: string;
  /**
   * Five characters or fewer standing for the shape, e.g. `9x9` or `+9x9`.
   *
   * What a puzzle listing shows. A row per puzzle has no room for "5-cross 9x9 (3x3 blocks)", which
   * is why a listing used to say nothing about the shape at all — and a collection somebody filled
   * themselves, where the shapes are mixed, is exactly where that is worst.
   */
  abbreviation: string;
  kind: GeometryKind;
  /** Number of symbols, i.e. the number of cells in a row, column or block. */
  size: number;
  blockSize: Point;
  gridCount: number;
  /** Distinct cells; a cell shared by two grids counts once. */
  cellCount: number;
  /** Rows and columns a renderer must provide. */
  extent: Point;
}

/** One of the sudokus a puzzle is made of. */
export interface Grid {
  id: number;
  name: string;
  /** Where this grid's own coordinates start in the shared space. */
  origin: Point;
  blockSize: Point;
  size: number;
}

/** A cell's identity and place. `id` is also its index in a puzzle's `values` string. */
export interface CellLayout {
  id: number;
  name: string;
  position: Point;
  /** Every grid the cell belongs to. More than one means it sits in an overlap. */
  gridIds: number[];
  /** The block it belongs to, which is what block borders are drawn from. */
  blockId: number;
}

export interface Geometry {
  summary: GeometrySummary;
  symbols: string[];
  grids: Grid[];
  cells: CellLayout[];
  /** How to build it, for the engine that runs in the player's browser. */
  recipe: GeometryRecipe;
}

/**
 * How to build a geometry: what the browser's engine (`src/Engine`) takes in place of an id, since
 * it has no catalogue to look one up in. Mirrors `GeometryRecipeDto`.
 */
export interface GeometryRecipe {
  kind: string;
  blockRows: number;
  blockCols: number;
  /** Where each grid sits, in the order that names them — a composed geometry only. */
  origins?: Point[] | null;
}

/**
 * How much of the store depends on one shape.
 *
 * `puzzleCount` of 0 means the shape can still be changed or deleted. A puzzle is a value string in
 * cell-id order, and moving a grid re-numbers the cells, so once puzzles exist the figure is fixed.
 */
export interface GeometryUsage {
  id: string;
  puzzleCount: number;
}

/**
 * Renaming a shape: its name, its short name, and nothing else.
 *
 * Separate from {@link ComposedShapeRequest} because it is the one edit allowed on *every* shape,
 * the built-in ones included. A built-in's figure is what the rest of the solution is tested
 * against and cannot move; what it is called is nobody's business but the user's.
 */
export interface GeometryLabelRequest {
  name: string;
  /** Blank or absent goes back to the short name the shape implies. */
  abbreviation?: string;
}

/**
 * Composing a new shape out of one or more grids of one kind.
 *
 * A shape, not a puzzle: what this creates is a geometry to lay puzzles out on later, which is why
 * it is posted to the geometries rather than into a collection.
 */
export interface ComposedShapeRequest {
  name: string;
  /**
   * Five characters or fewer for the listings that have room for nothing longer. Derived from the
   * shape when left out, so that a shape always has one.
   */
  abbreviation?: string;
  /** Rows and columns of one block, the same for every grid. */
  blockSize: Point;
  /**
   * Where each grid's top-left cell sits, in cells. Every row must be a multiple of the block
   * height and every column a multiple of the block width: an overlap has to be a union of whole
   * blocks. The server moves the figure to the corner and puts the grids in reading order, so the
   * same figure laid out in a different sequence is the same shape rather than a second one.
   */
  origins: Point[];
  /** The id to store it under. Derived from the name when left out, which is the normal case. */
  id?: string;
}

export type SolutionState = 'Open' | 'Solved' | 'Invalid' | 'Unkown';

export interface CellState {
  id: number;
  /** The symbol the cell holds, absent when the cell is empty. */
  value?: string;
  /** Whether the value is a clue rather than something entered or deduced. */
  given: boolean;
  candidates: string[];
}

export interface Puzzle {
  geometryId: string;
  name: string;
  /** One character per cell in cell-id order, `0` for empty. */
  values: string;
  state: SolutionState;
  givens: number[];
  cells?: CellState[];
  /**
   * What the engine measured, when this puzzle came out of the store. Absent for one built from a
   * value string, which has no identity to have been rated under.
   */
  rating?: Rating;
  /** What the corpus claimed before this engine looked. Not comparable with `rating`. */
  sourceDifficulty?: string;
  /**
   * What a person called this puzzle, shown wherever its id would otherwise be. Absent until
   * somebody names one, and absent entirely for a puzzle built from a value string.
   *
   * Distinct from `name`, which is the corpus's and which the next import rewrites.
   */
  label?: string;
  /** When the row was written, ISO 8601. Absent for a puzzle that is not stored. */
  createdAt?: string;
  /**
   * The puzzle's own public id, when it came out of the store. Absent for one built from a value
   * string, which has no identity — and which therefore cannot be recorded as solved.
   */
  id?: string;
}

/**
 * Somebody who plays.
 *
 * What a player has entered on a board stays in their browser; what they have achieved is a row on
 * the server, so clearing site data does not lose a year of solves and one person on two devices is
 * one person. A player is chosen rather than logged into: an installation is a household.
 */
export interface Player {
  /** Stable id used in urls, e.g. `player-1`. */
  id: string;
  name: string;
  /** How many puzzles this player has solved. */
  solved: number;
  createdAt: string;
}

/** Adding a player. The id is derived from the name unless one is given. */
export interface PlayerRequest {
  name: string;
  id?: string;
}

/**
 * A player seen from the other side: not what they have solved, but whether they may sign in and
 * what they are allowed to do.
 *
 * The same row as {@link Player}. Two views because they answer to different people — the player app
 * shows a name, and the builder's account screen is about addresses and permissions.
 */
export interface Account {
  id: string;
  name: string;
  /** What they sign in with. Absent for a household row nobody has given an address. */
  email?: string;
  /** Whether they may also reach the endpoints that write the corpus. */
  isAdmin: boolean;
  /** Whether they may sign in at all. Turning this off signs every device of theirs out at once. */
  enabled: boolean;
  /** When they were first given an address. Absent for a row that never has been. */
  invitedAt?: string;
  createdAt: string;
  /** How many puzzles they have solved, so a row is recognisable as a person. */
  solved: number;
  /** How many devices they are signed in on now. */
  devices: number;
}

/** Adding somebody. Without an address they are a household player with no way in from outside. */
export interface AccountRequest {
  name: string;
  email?: string;
  isAdmin?: boolean;
}

/**
 * Changing somebody. Only the fields that are given are written, so a screen that edits one thing
 * sends one thing.
 *
 * An address cannot be taken away again — an account with no address is one nobody can sign in to,
 * which is what `enabled` says far more clearly.
 */
export interface AccountUpdate {
  name?: string;
  email?: string;
  isAdmin?: boolean;
  enabled?: boolean;
}

/**
 * What one player has made of one puzzle: their first solve of it, and how often they have done it.
 *
 * The first rather than the best, because that is the attempt two people can be compared on — a
 * second run at a grid somebody already knows is quicker for reasons that say nothing about them.
 */
export interface PlayerResult {
  playerId: string;
  puzzleId: string;
  /**
   * Who this is, by name. Filled in on a leaderboard, where the rows are about other people, and
   * absent from a player's own history, where it would say the same thing on every row.
   */
  playerName?: string;
  /**
   * The collections the puzzle is in — on the circle's list of results only, which the central
   * leaderboard sorts into families by their names. Empty for a puzzle the library no longer has.
   */
  collectionIds?: string[];
  /** How long the first solve took, by the player's own clock. */
  elapsedMs: number;
  /**
   * How many *distinct* hints that solve needed. Pressing Hint twice without changing the board is
   * being told the same thing twice, and counts once.
   */
  hintsUsed: number;
  /**
   * Whether that solve had its marks filled in by the app rather than written out by hand.
   *
   * Absent on a host older than this field, which reads as not having used it — the same shape
   * every added field on this type takes.
   */
  marksFilled?: boolean;
  /**
   * How many distinct boards that solve was checked on. Checking twice without changing anything is
   * asking the same question twice, so it counts once — the same rule as the hints. Absent on a host
   * older than this field.
   */
  checks?: number;
  /** When this puzzle was first solved — the solve being reported. A later solve does not move it. */
  firstSolvedAt: string;
  /** When it was last finished: the same as the first, until it is done again. */
  lastSolvedAt: string;
  /** How many times this player has finished it. At least 1. */
  solves: number;
  puzzleLabel?: string;
  geometryId?: string;
  rating?: Rating;
  /**
   * Whether the puzzle this solve is about is still in the corpus.
   *
   * False means the record stands but the grid behind it is gone — a deleted puzzle, or a corpus
   * this record predates — and everything the corpus would have said about it is absent. Such a row
   * is shown and not offered as something to open: the solve happened, the puzzle did not survive.
   *
   * Optional because a host older than this field never said, and "it did not say" has to read as
   * the ordinary case rather than as every solve having lost its puzzle.
   */
  inStore?: boolean;
  /**
   * The clues of the puzzle that was solved, from the copy the user store keeps.
   *
   * Sent only when `inStore` is false — while the corpus has the puzzle there is a better answer a
   * request away, and a career of clue strings on every listing is width spent on the rare case.
   * With it, a solve whose puzzle has been deleted still opens: the board is rebuilt from these
   * rather than fetched. Absent as well for a solve so old that no copy was ever taken, which is
   * the one case that cannot be shown again.
   */
  values?: string;
  /**
   * Whether the first solve was made together with a friend, on a shared board. Both players are
   * filed the whole solve — time, help, points — and this is what says it was not one person's
   * work. Absent on a host older than this field, which reads as a solve made alone.
   */
  collaborative?: boolean;
}

// ---- playing together ---------------------------------------------------------------------------
// Mirrors src/Api/Contracts/Coop.cs.

/** One of the two players on a shared board, and the grids they may write in. */
export interface CoopPlayer {
  id: string;
  name: string;
  /** Grid ids, as the geometry numbers them. */
  grids: number[];
}

/** One cell as it stands: one character for the value (`0` for none), and the marks run together. */
export interface CoopCell {
  id: number;
  value: string;
  marks: string;
}

/**
 * Everything about a shared game that is not the board, sent with every change.
 *
 * `version` counts every event the game has been through — moves, arrivals, help — which is what
 * lets a client put the stream and the replies to its own requests into one order.
 */
export interface CoopStatus {
  version: number;
  /** The shared clock as of the moment this was sent. It runs while either player is watching. */
  elapsedMs: number;
  running: boolean;
  /** Which of the two have the board in front of them right now. */
  present: string[];
  hintKeys: string[];
  checkKeys: string[];
  marksFilled: boolean;
  /** How many of the host's own moves Undo can still take back. */
  hostUndo: number;
  /** The same, for the guest. */
  guestUndo: number;
  /** Whether the guest has said yes. */
  accepted: boolean;
  /**
   * Which of the two have left and not come back. The game goes on while one of them is still in
   * it, and whoever left can rejoin without being asked again; it ends when both have gone.
   */
  left: string[];
  /** The two records — host's first — once the board has been filled in correctly. */
  results?: PlayerResult[];
}

/** A shared game, whole. */
export interface CoopGame {
  id: string;
  puzzleId: string;
  geometryId: string;
  name: string;
  /**
   * What the shape is called, e.g. "Twin 9x9" — what an invitation says it is to, since the
   * puzzle's own name is often only a date.
   */
  shape: string;
  clues: string;
  host: CoopPlayer;
  guest: CoopPlayer;
  values: string;
  /** One entry per cell, the symbols marked there run together. */
  marks: string[];
  status: CoopStatus;
  createdAt: string;
  updatedAt: string;
}

/** Asking a friend to solve a multi-grid puzzle together. */
export interface CoopInviteRequest {
  puzzleId: string;
  friendId: string;
  name?: string;
}

/** Help one of the two has had, added to what the game has had. */
export interface CoopHelpRequest {
  hintKey?: string;
  checkKey?: string;
  marksFilled?: boolean;
}

/**
 * Something that happened to a shared game.
 *
 * - `snapshot`: the whole game — the first thing a stream sends.
 * - `change`: cells somebody changed, as they now stand, and the status.
 * - `status`: the status alone — somebody arrived or went away, left the game or came back, or had
 *   some help.
 * - `ended`: the second of the two has left, and the game is over unsolved.
 */
export interface CoopEvent {
  kind: 'snapshot' | 'change' | 'status' | 'ended';
  status?: CoopStatus;
  game?: CoopGame;
  by?: string;
  cells?: CoopCell[];
}

// ---- duels --------------------------------------------------------------------------------------
// Mirrors src/Api/Contracts/Duel.cs.

/** One of the two in a duel, and how far they have got. */
export interface DuelPlayer {
  id: string;
  name: string;
  /** How many of the cells the clues leave empty they have filled, right or wrong. */
  filled: number;
}

/**
 * Where a duel stands: waiting for an answer, counting down to the start, being raced, or over —
 * won, forfeited, declined, withdrawn or called off.
 */
export type DuelState = 'invited' | 'countdown' | 'playing' | 'over';

/** How a duel ended. `aborted` is called off: one of them had already solved or started the puzzle. */
export type DuelOutcome = 'solved' | 'forfeit' | 'declined' | 'withdrawn' | 'aborted';

/** A duel, whole — sent again with every change. */
export interface Duel {
  id: string;
  puzzleId: string;
  geometryId: string;
  name: string;
  /** What the shape is called, e.g. "Standard 9x9". */
  shape: string;
  clues: string;
  challenger: DuelPlayer;
  opponent: DuelPlayer;
  /** How many cells the clues leave empty — what a full progress bar is. */
  blanks: number;
  state: DuelState;
  /**
   * How long until the start, as of the moment this was sent; negative once it has started, by how
   * long ago. Relative, so a device whose clock is out still starts on the same beat as the other.
   */
  startsInMs?: number;
  outcome?: DuelOutcome;
  /** Who won a duel point by it. */
  winnerId?: string;
  /** Who ended it by going: forfeited, declined or withdrew. */
  leftBy?: string;
  /** Why it was called off, when it was. */
  note?: string;
  /** How long the winner took, when the board decided it. */
  winnerMs?: number;
  /** A later event has a higher one. */
  version: number;
  createdAt: string;
  finishedAt?: string;
}

/** Challenging a friend to race on one puzzle. */
export interface DuelChallengeRequest {
  puzzleId: string;
  friendId: string;
  name?: string;
}

/** Recording that a player has finished a puzzle. */
export interface RecordSolveRequest {
  puzzleId: string;
  /** What the player's clock read — time spent on the puzzle, not time since it was opened. */
  elapsedMs: number;
  /** How many distinct hints it took. Only the client can tell a second press from a second hint. */
  hintsUsed: number;
  /**
   * Whether the player had the app fill the marks in. Only the client knows: the fill is a
   * board edit like any other, and the finished grid that reaches the server looks the same either
   * way.
   */
  marksFilled?: boolean;
  /** How many distinct boards the player asked to have checked. Only the client can tell them apart. */
  checks?: number;
}

/**
 * A board a player put aside to come back to: the values and every mark, kept by the server,
 * one per player per puzzle. Saving again replaces it, and solving the puzzle throws it away.
 */
export interface RestorePoint {
  puzzleId: string;
  /** One character per cell in cell-id order, `0` for an empty cell. */
  values: string;
  /** One entry per cell in cell-id order, the symbols marked there run together; empty for none. */
  marks: string[];
  /** When it was saved, so that going back to it can say which board it is. */
  savedAt: string;
}

/** Putting a board aside. The same two halves a hint request carries. */
export interface SaveRestorePointRequest {
  values: string;
  marks: string[];
}

/**
 * How one puzzle has gone for the reader and their friends, quickest first solve first. A
 * stranger's solves are not on it: who is, is decided by who asked.
 */
export interface PuzzleLeaderboard {
  puzzleId: string;
  results: PlayerResult[];
}

/**
 * Keeping a puzzle read off paper: the shape and the clues, never the picture and never what was
 * written on the page. The server counts the solutions and rates it itself; mirrors `ScanRequestDto`.
 */
export interface ScanRequest {
  geometryId: string;
  /** The clues, one character per cell in cell-id order, `0` or `.` for none. */
  values: string;
  /** What the player calls it. Theirs alone. */
  label?: string | null;
}

/**
 * What became of a scan: `library` — the corpus has it, nothing was copied, and this is that
 * puzzle; `kept` — new, and added; `shared` — somebody scanned it first and this player now has it
 * too; `again` — this player had scanned it before.
 */
export type ScanOutcome = 'library' | 'kept' | 'shared' | 'again';

export interface ScanResult {
  /** The id to open it by: the library's, or the scan's. */
  puzzleId: string;
  geometryId: string;
  outcome: ScanOutcome;
  /** The library's name for a library puzzle; this player's own for a scan. */
  label?: string | null;
  rating?: Rating;
  /** Who scanned it first, by name; absent for a library puzzle. */
  firstScannedBy?: string | null;
}

/** One puzzle in a player's Scanned list: one they scanned, or one a friend did. */
export interface ScannedPuzzle {
  puzzleId: string;
  geometryId: string;
  givens: string;
  /** This player's name for it, else a friend's who scanned it. */
  label?: string | null;
  rating?: Rating;
  /** Whether this player scanned it themselves, which is what lets them name it. */
  mine: boolean;
  scannedAt: string;
  /** Everybody in the reader's circle who scanned it, the reader first. */
  scannedBy: string[];
  /** Whoever scanned it first, who may be outside the circle. */
  firstScannedBy?: string | null;
}

/** Naming a scan in your own list; null or blank clears the name. */
export interface ScanLabelRequest {
  label: string | null;
}

/** One board in a game's undo stack: the same two halves a restore point has. */
export interface StoredBoard {
  values: string;
  marks: string[];
}

/**
 * A game in progress as a list shows it: what it is, how far in, and enough to lay the board out
 * again — without the board itself, the marks or the undo stack.
 */
export interface SavedGameSummary {
  puzzleId: string;
  geometryId: string;
  name: string;
  /** The puzzle's clues, so a board can be laid out without asking for the puzzle. */
  clues: string;
  /** How many cells hold a value, clues included. */
  filled: number;
  total: number;
  elapsedMs: number;
  startedAt: string;
  savedAt: string;
  /** What the corpus says the puzzle is worth, while it still has it. */
  rating?: Rating;
  sourceDifficulty?: string;
}

/**
 * A game in progress, whole: everything needed to carry on exactly where it was left. Kept by the
 * server, so that a game follows its player from one device to the next, and read by nobody but
 * that player — friendship does not reach it.
 */
export interface SavedGameState {
  puzzleId: string;
  geometryId: string;
  name: string;
  clues: string;
  values: string;
  marks: string[];
  /** The undo stack, oldest first. */
  history: StoredBoard[];
  elapsedMs: number;
  /** The distinct hints this attempt has had, by identity — see `hintKey`. */
  hintKeys: string[];
  /** The distinct boards this attempt has been checked on, by identity — see `checkKey`. */
  checkKeys: string[];
  marksFilled: boolean;
  startedAt: string;
  savedAt: string;
}

/** Writing a game in progress down. Replaces whatever the player had saved on that puzzle. */
export interface SaveGameRequest {
  name: string;
  values: string;
  marks: string[];
  history: StoredBoard[];
  elapsedMs: number;
  hintKeys: string[];
  checkKeys: string[];
  marksFilled: boolean;
}

/** Where two players stand with each other, from the point of view of the one asking. */
export type FriendRelation = 'none' | 'friend' | 'incoming' | 'outgoing';

/** Somebody a player could ask to be friends with, or already has. */
export interface PlayerRelation {
  id: string;
  name: string;
  relation: FriendRelation;
}

/** A friend, and how many puzzles they have solved. */
export interface Friend {
  id: string;
  name: string;
  solved: number;
  /** When the friendship was accepted. */
  since: string;
}

/** A request one way or the other that nobody has answered yet. */
export interface PendingFriend {
  id: string;
  name: string;
  requestedAt: string;
}

/** Everybody a player is connected to, split by where each of them stands. */
export interface Friends {
  friends: Friend[];
  /** Asked by somebody else, waiting for this player's answer. */
  incoming: PendingFriend[];
  /** Asked by this player, waiting for the other's. */
  outgoing: PendingFriend[];
}

export interface PuzzleRequest {
  geometryId: string;
  values: string;
  name?: string;
}

/**
 * Asking for a hint on a board in progress. The marks go too: a hint worked out from the values
 * alone re-derives every candidate, and so offers eliminations the player made long ago.
 */
export interface HintRequest {
  geometryId: string;
  /** The board as it stands. */
  values: string;
  /** The puzzle as it was given — what the board and the marks are checked against. */
  clues?: string;
  /**
   * One entry per cell in cell-id order, the symbols marked there run together. An empty entry is
   * a cell with nothing written in it, and is left to the engine's candidates.
   */
  marks?: string[];
}

/**
 * What a hint has to say; at most one part is filled. A wrong value comes first, because the
 * candidates around it are wrong too; then marks that have lost the answer; and only a board with
 * neither gets a deduction, since reasoning from a broken board proves things that are not true.
 */
export interface Hint {
  /** The next deduction, made from the player's own marks. */
  step: SolveStep | null;
  /** Cells holding a value the solution does not. */
  wrongValues: number[];
  /** Cells whose marks no longer include the answer. Only the cell: the symbol is the answer. */
  missingCandidates: number[];
  /**
   * The premise behind `step`, in the roles a worked example uses — what "More…" draws. It comes
   * with the step rather than on asking, so seeing it is not a second hint. Absent (or null) with
   * no step, for a technique that reports no evidence, and from a host older than the field.
   */
  pattern?: AnnotationSet | null;
  /** The argument in a sentence, as the technique puts it, when it does. */
  note?: string | null;
}

export type StrategyLevel =
  | 'Undefined'
  | 'Beginner'
  | 'Intermediate'
  | 'Advanced'
  | 'Expert'
  | 'Machine';

export interface CellChange {
  cellId: number;
  cellName: string;
  symbols: string[];
}

export interface SolveStep {
  index: number;
  strategy: string;
  level: StrategyLevel;
  priority: number;
  /** `Cell` places a value, `PencilMark` eliminates candidates. */
  type: 'Cell' | 'PencilMark' | 'Undefined';
  changes: CellChange[];
}

/**
 * How hard a solve was, in numbers rather than in one word.
 *
 * The hardest technique a solve needed is a poor ordering on its own: against the four bundled
 * OpenSudoku collections it ranks their own easy-to-very-hard ordering at 0.46, where `totalScore`
 * manages 0.82. See `SolveMetrics` on the server for what each of these predicts.
 */
export interface SolveMetrics {
  /**
   * Score of the hardest technique needed, on the catalogue's 4-500 scale. 5 or less means the
   * puzzle needed nothing but full houses and cross-hatching - no marks anywhere.
   */
  maxScore: number;
  /** Every deduction's score added up - the whole cost of the solve. */
  totalScore: number;
  /** Deductions in the solve, as opposed to changed cells. */
  deductionCount: number;
  /** Mean score per deduction. Size-independent, unlike the total. */
  effort: number;
  techniqueCount: number;
  /** Longest run of deductions that placed nothing. */
  longestEliminationRun: number;
  firstMoveScore: number;
  /** Hardest technique needed to place the first value. */
  firstPlacementScore: number;
  /**
   * Mean number of ways forward over the solve's opening, or absent when nothing measured it -
   * measuring roughly doubles the cost of a solve, so most ratings do not carry it.
   */
  meanOptions?: number;
  minOptions?: number;
  /** Positions that offered exactly one way forward. */
  forcedStepCount?: number;
  /**
   * Cells the solve left empty - 0 when it finished, absent for a rating measured before this was
   * recorded.
   *
   * This is what orders solves that did not finish. `totalScore` cannot: on one of those it is the
   * sum over the deductions that happened, so it says how far the catalogue got rather than how
   * hard the puzzle is - and says it backwards, since a puzzle abandoned two cells from the end
   * totals more than one abandoned on the first move.
   */
  cellsLeft?: number;
}

export interface Difficulty {
  /** What to call the puzzle: the harder of what its techniques demand and what its effort demands. */
  level: StrategyLevel;
  /** Hardest technique level the solve needed, on its own. */
  maxLevel: StrategyLevel;
  solved: boolean;
  /** How often the solver had to guess. Anything above 0 means "machine" difficulty. */
  backtrackCount: number;
  /** Changed cells in the path. `metrics.deductionCount` counts the deductions. */
  stepCount: number;
  metrics: SolveMetrics;
  strategyCounts: Record<string, number>;
}

export interface SolveResult {
  /** 0 unsolvable, 1 proper, 2 or more ambiguous. */
  solutionCount: number;
  values: string;
  state: SolutionState;
  iterations: number;
  elapsedMs: number;
}

export interface AnalysisResult {
  puzzle: Puzzle;
  difficulty: Difficulty;
  path: SolveStep[];
  elapsedMs: number;
}

export type JobStatus = 'Pending' | 'Running' | 'Succeeded' | 'Failed' | 'Cancelled';

/**
 * Work the server does off the request thread, and its result once it has one.
 *
 * `Cancelled` is a job somebody stopped, which is a different thing from one that failed: nothing
 * went wrong, and there is no error to show. Only a queue whose work watches its token can report
 * it — see `cancelBuild`.
 */
export interface Job<TResult = AnalysisResult> {
  id: string;
  status: JobStatus;
  createdAt: string;
  completedAt?: string;
  result?: TResult;
  error?: string;
}

export interface Strategy {
  /** Stable url-safe id, e.g. `x-wing`. Safe to link to; the display name is not. */
  slug: string;
  name: string;
  level: StrategyLevel;
  priority: number;
  type: 'Cell' | 'PencilMark' | 'Undefined';
  requiresUniqueSolution: boolean;
}

/**
 * A named set of stored puzzles.
 *
 * A collection used to be a folder, which is why this once had to report whether its files were
 * present. Membership is a table now, so a collection either holds puzzles or does not.
 */
export interface Collection {
  id: string;
  name: string;
  description?: string;
  count: number;
  /**
   * Whether this collection can be renamed, deleted, or saved into. False for anything an importer
   * owns: a corpus collection's name is a consequence of what was imported, and a rename would
   * either be undone by the next import or fight with it.
   */
  editable: boolean;
}

/**
 * One name given to the puzzles of a collection, and what can be had under it.
 *
 * A collection whose puzzles are named for dates is a series, and offering "this week's clover, at
 * a difficulty you can actually get" asks two things: which days exist, and what is behind each.
 * Both are answered here in one round trip, so neither has to be guessed at from a calendar or
 * discovered by asking for a puzzle and being told there is none.
 */
export interface CollectionLabel {
  /**
   * What the puzzles are called, or absent for the ones nobody has named. The unnamed are one
   * group rather than left out: a collection with no series in it is still a collection, and its
   * difficulties are still worth knowing.
   */
  label?: string;
  /** How many puzzles of the collection carry this label. */
  count: number;
  /**
   * The difficulty words available under it, easiest first, in the vocabulary `PuzzleFilter`'s
   * `difficulty` takes — so an offer built from this is an offer that can be met. Measured by the
   * current technique catalogue only, which is why a puzzle nothing has measured lately adds to
   * `count` and to nothing here.
   */
  difficulties: string[];
}

/** Creating or renaming a collection. The id never changes on a rename. */
export interface CollectionRequest {
  name: string;
  id?: string;
  description?: string;
}

/**
 * Naming a stored puzzle, or clearing the name it has.
 *
 * Blank and absent mean the same thing: no label, and the id stands in again. Allowed on any
 * puzzle, an imported one included — nothing but a person writes this column, so no import undoes
 * it, and it is not part of the content hash, so the id and the ratings stand.
 */
export interface PuzzleLabelRequest {
  label?: string | null;
}

/**
 * Moving puzzles from one collection into another, or copying them there.
 *
 * A collection is not a folder — a puzzle can be in any number of them — so a move is two edits to
 * the filing and none to the puzzle: the same id, url, label and ratings wherever it ends up.
 */
export interface MovePuzzlesRequest {
  /** The collection they are in now. Only puzzles actually in it are touched. */
  from: string;
  /** The puzzles to move, by id. Give this *or* `matching`, not both and not neither. */
  puzzleIds?: string[];
  /** A filter over `from` instead of a list — "everything the listing is showing". */
  matching?: PuzzleFilter;
  /**
   * Leave them in `from` as well.
   *
   * The only thing that can be done out of a collection an importer owns: taking a puzzle out of
   * one would be undone by the next import, so a move out of one is refused.
   */
  copy?: boolean;
}

/** What a move did. */
export interface MovePuzzlesResult {
  /** How many puzzles the request picked out of the source. */
  matched: number;
  /** How many of those the target did not already hold. */
  added: number;
  /** How many left the source. 0 for a copy. */
  removed: number;
  copied: boolean;
}

/** How a run of dates is spelled out, for naming a collection a puzzle at a time. */
export type LabelSeries = 'daily' | 'weekly' | 'monthly';

/** Naming every puzzle in a collection that nobody has named yet, as a run of dates. */
export interface LabelSeriesRequest {
  scheme: LabelSeries;
  /** `YYYY-MM-DD`. The date the first of them gets; the rest follow in stored order. */
  start: string;
}

/** What a bulk labelling did. */
export interface BulkLabelResult {
  /** How many puzzles were renamed. 0 is a normal answer, not a failure. */
  changed: number;
  /** The label the first of them got, or absent when none were. */
  first?: string;
  /** The label the last of them got, or absent when none were. */
  last?: string;
}

/** Saving a puzzle laid out in the builder into a collection. */
export interface SavePuzzleRequest {
  geometryId: string;
  values: string;
  name?: string;
}

/** What the engine made of a puzzle. */
export interface Rating {
  /** What the puzzle is called: the harder of what its techniques demand and what its effort demands. */
  level: StrategyLevel;
  /** Hardest technique level the solve needed, on its own. */
  maxLevel: StrategyLevel;
  /** The familiar shorthand: `expert`, `expert+`, `machine`. */
  label: string;
  solved: boolean;
  backtrackCount: number;
  stepCount: number;
  /** The numbers the level was written from, or absent for a rating measured before they existed. */
  metrics?: SolveMetrics;
  /**
   * Whether this was measured against the technique catalogue the server is running, and against
   * the definition of the metrics it uses. A stale rating is shown as stale rather than passed off
   * as current — which is what a difficulty baked into a file name could never do.
   */
  current: boolean;
  /**
   * How many cells each technique changed, highest first. Present when a puzzle is asked for by id and
   * absent from a listing, where a hundred rows would each carry a dictionary to show one word.
   * It is what lets an opened puzzle report what it cost without the solve being run again.
   */
  strategyCounts?: Record<string, number>;
  /** Wall-clock time the measured solve took, on a puzzle asked for by id. */
  elapsedMs?: number;
  /** When the measurement was taken, on a puzzle asked for by id. */
  ratedAt?: string;
  /**
   * How often each technique was applied — a placement once per value, an elimination once per time
   * the solver turned to it — on a puzzle asked for by id. Absent from a rating measured before it
   * was kept. `strategyCounts` counts changed cells instead, which weighs a technique by how much
   * it cleared rather than by how often it was used.
   */
  strategyApplications?: Record<string, number>;
}

export interface PuzzleSummary {
  /** Public id, stable across re-imports. This is what links use. */
  id: string;
  name?: string;
  puzzleTypeId: string;
  geometryId: string;
  givenCount: number;
  /** What the corpus claimed before this engine looked. Not comparable with `rating`. */
  sourceDifficulty?: string;
  rating?: Rating;
  /** What a person called this puzzle. A listing shows it in place of `id`. */
  label?: string;
  /** When the row was written, ISO 8601. */
  createdAt?: string;
}

/** One page of a puzzle listing, plus how many there are in total. */
export interface PuzzlePage {
  puzzles: PuzzleSummary[];
  total: number;
  page: number;
  pageSize: number;
}

/**
 * A pass that rates every puzzle without a current rating.
 *
 * Measured in days over a corpus of millions, so it reports progress and can be stopped. It is
 * resumable by construction: each rating is written as it is made and the queue is "what has no
 * rating from this catalogue", so starting again continues rather than repeats.
 */
export interface RatingRun {
  running: boolean;
  /** Asked to stop, finishing the puzzle in hand. */
  stopping: boolean;
  collectionId?: string;
  rated: number;
  skipped: number;
  /** Counted when the run starts, then decremented — counting millions of rows per poll is not free. */
  remaining: number;
  current?: string;
  /** Cores the run is rating on. Ratings are independent, so a run uses the whole machine. */
  workers: number;
  startedAt?: string;
  finishedAt?: string;
  elapsedMs: number;
  perMinute: number;
  /** `Stalled` means the queue head is puzzles this build cannot construct; `error` says how many. */
  outcome?: 'Completed' | 'Stopped' | 'Stalled' | 'Failed';
  error?: string;
}

/**
 * Asking for a number of fresh puzzles of a wanted difficulty.
 *
 * `difficulty` is the word a rating would be labelled with, and the same one a listing is filtered
 * by — so what a run was asked for is what the filter finds afterwards. Omit it for whatever the
 * generator happens to produce.
 */
export interface GenerationRequest {
  geometryId: string;
  /** One difficulty, for a caller that only ever wants one. Folded in with `difficulties`. */
  difficulty?: string;
  /**
   * The difficulties to make, or empty for whatever turns up.
   *
   * Several rather than one because that is what a batch usually is — a month of puzzles across the
   * range, not a hundred of one level.
   */
  difficulties?: string[];
  /**
   * How many to make *of each* difficulty — or how many altogether when none was chosen.
   *
   * Per difficulty rather than across them because the levels do not turn up equally often: a
   * hundred puzzles asked for as "beginner or expert" would come back a hundred beginners.
   */
  count: number;
  collectionId?: string;
  /** Cores to use. Every one of them when omitted, and never more than the machine has. */
  workers?: number;
}

/**
 * What a generating run is doing, or did.
 *
 * The generator cannot be aimed: a difficulty is reached by making puzzles and discarding the ones
 * that miss, so `attempts` climbs far faster than `made` and a rare target may never arrive at all.
 * That is what `seen` is for — it says whether the target is rare on this shape or out of reach.
 */
export interface GenerationRun {
  running: boolean;
  /** Asked to stop. Workers leave off mid-measurement, so this is normally gone by the next poll. */
  stopping: boolean;
  geometryId: string;
  /** The single difficulty being made, or absent when several are or none is. */
  difficulty?: string;
  /** Every difficulty being made, easiest first. Empty when the run keeps whatever turns up. */
  difficulties: string[];
  /** How many of *each* difficulty were asked for. */
  perDifficulty: number;
  collectionId: string;
  /** `perDifficulty` times the number of difficulties, or just `perDifficulty` when there are none. */
  wanted: number;
  made: number;
  /** How many of each difficulty have been kept. The total says nothing about which are outstanding. */
  madeByDifficulty: Record<string, number>;
  /** Puzzles generated and measured, matched or not. */
  attempts: number;
  /**
   * Matches that were a puzzle the run had already made. Identity is the content, so one of those
   * is the same row rather than a second. Always 0 on a 9x9; routine on a 4x4, where it is why a
   * run can stop finding anything new well before it reaches its count.
   */
  repeats: number;
  /** Cores the run is using. */
  workers: number;
  /** What the attempts turned out to be, by label. */
  seen: Record<string, number>;
  /** Ids of what the run stored, oldest first. */
  puzzleIds: string[];
  startedAt?: string;
  finishedAt?: string;
  elapsedMs: number;
  perMinute: number;
  outcome?: 'Completed' | 'Stopped' | 'Failed';
  /**
   * The run was declared over on the stop deadline rather than because its workers had all
   * finished. What they were measuring is thrown away; the cores come back as each one notices.
   */
  abandoned: boolean;
  error?: string;
}

/**
 * Asking for a puzzle with more than one solution to be given clues until it has exactly one.
 *
 * `preferred` says where the new clues should go first. It is a hint, not a requirement that every
 * one of them gets a clue: the search stops as soon as the puzzle is proper.
 */
export interface BuildRequest {
  geometryId: string;
  values: string;
  name?: string;
  preferred?: number[];
}

export interface BuildResult {
  puzzle: Puzzle;
  /** How many clues had to be added. Zero when it was already proper. */
  addedClues: number;
  elapsedMs: number;
}

/** Everything optional; the filters combine with and. */
export interface PuzzleFilter {
  collection?: string;
  type?: string;
  geometry?: string;
  /** A rating level, or `machine` for the puzzles the human solver could not finish. */
  difficulty?: string;
  /**
   * Only the puzzles called exactly this — an exact match, never a prefix.
   *
   * What addresses one entry of a dated series: the daily challenge of a day is that collection
   * filtered to that day's label. `getCollectionLabels` is how a client learns which labels exist.
   */
  label?: string;
  /**
   * Lowest `metrics.totalScore` to accept — the whole cost of the measured solve. Spelled out
   * rather than shortened to `minScore`, because `maxScore` is already a metric of its own and it
   * means the hardest single technique rather than a ceiling.
   *
   * Only reaches puzzles the solver finished, and cannot be combined with `difficulty: 'machine'`:
   * a cost is a question about a solve, and those are the puzzles that never had one.
   */
  minTotalScore?: number;
  /** Highest `metrics.totalScore` to accept. */
  maxTotalScore?: number;
  /**
   * What to order the page by: `id` (the default, stored order), `givens`, `totalScore`, `maxScore`,
   * `deductions` or `cellsLeft`. Ties break on stored order, so paging stays stable.
   *
   * The four that read a rating only reach the puzzles that have a current one, and `total` comes
   * back narrowed to say so. The three that read a *cost* only reach the solves that finished —
   * `cellsLeft` is the one for the solves that did not, and the only one `difficulty: 'machine'`
   * can be combined with.
   */
  sort?: string;
  /** Order the other way. Unknown values stay last either way. */
  desc?: boolean;
  page?: number;
  pageSize?: number;
}

/**
 * A filter for the random route, which can also say what *not* to draw.
 *
 * Separate from {@link PuzzleFilter} because these two only mean anything to a draw. A listing
 * that quietly left rows out would be a page whose total did not match what was on it, so the
 * route does not take them and this type is what says so.
 *
 * The two halves are known in different places, which is why they are two fields. What somebody
 * has *finished* is a row on the server, so the server is told who to ask about; what they are
 * *part-way through* is in this browser and nowhere else, so those ids have to be sent.
 */
export interface RandomPuzzleFilter extends PuzzleFilter {
  /** Leave out everything this player has already solved. Their id, or absent for nobody. */
  unsolvedBy?: string;
  /** Public ids to leave out on top of that — the games open in this browser. */
  exclude?: string[];
}

/**
 * The part an annotated cell, candidate or partition plays in a technique's argument.
 *
 * One vocabulary across all 38 techniques, so a reader who learns the legend once can read every
 * diagram. `SetA`/`SetB` deliberately cover several ideas that are the same shape — a fish's base
 * and cover lines, the two colours of simple colouring, the two almost locked sets of an ALS-XZ,
 * the floor and roof of a unique rectangle — because giving each family its own pair of colours
 * would defeat the point of having a legend at all.
 */
export type EvidenceRole =
  | 'None'
  | 'Pattern'
  | 'SetA'
  | 'SetB'
  | 'Pivot'
  | 'Pincer'
  | 'Fin'
  | 'Extra'
  | 'Target'
  | 'Placed'
  | 'Witness';

/** `Strong`: exactly one of the two is true. `Weak`: at most one. */
export type LinkKind = 'Strong' | 'Weak';

/** How strong an example's "nothing easier applies here" claim is. */
export type Minimality = 'Minimal' | 'Focused' | 'Illustrative';

export interface CellAnnotation {
  cellId: number;
  role: EvidenceRole;
  note?: string;
}

export interface CandidateAnnotation {
  cellId: number;
  symbol: string;
  role: EvidenceRole;
  note?: string;
}

export interface PartitionAnnotation {
  partitionId: number;
  name: string;
  type: 'Row' | 'Column' | 'Block' | 'RowColumn' | 'None';
  /** The house's cells, so it can be outlined without knowing anything about the geometry. */
  cellIds: number[];
  role: EvidenceRole;
  note?: string;
}

export interface Link {
  fromCellId: number;
  fromSymbol: string;
  toCellId: number;
  toSymbol: string;
  kind: LinkKind;
}

/** The premise. The conclusion is the example's `eliminations` and `placements`. */
export interface AnnotationSet {
  cells: CellAnnotation[];
  candidates: CandidateAnnotation[];
  partitions: PartitionAnnotation[];
  links: Link[];
}

export interface ExampleSource {
  /** `mined` from a bundled corpus, or `handmade` where no corpus contains the frame. */
  kind: string;
  collection?: string;
  puzzle?: string;
  step?: number;
}

export interface TechniqueExample {
  id: string;
  geometryId: string;
  minimality: Minimality;
  /** Cheaper techniques that also fire here. Empty when the example is `Minimal`. */
  alsoFires: string[];
  values: string;
  /** Only the cells that have candidates; a position past the singles needs them to be rebuilt. */
  cells: CellState[];
  annotations: AnnotationSet;
  eliminations: CellChange[];
  placements: CellChange[];
  source: ExampleSource;
  note?: string;
}

export interface Technique {
  slug: string;
  name: string;
  level: StrategyLevel;
  priority: number;
  type: 'Cell' | 'PencilMark' | 'Undefined';
  requiresUniqueSolution: boolean;
  summary: string;
  /** Several paragraphs, separated by blank lines. */
  description: string;
  referenceUrl?: string;
  exampleCount: number;
  /** How many practice boards ship for it. */
  practiceCount: number;
}

export interface TechniqueDetail {
  technique: Technique;
  examples: TechniqueExample[];
}

/**
 * One place a technique applies on a practice board: the pattern, and what it proves.
 *
 * Only ever sent once the player has earned it — by making the move, asking for the answer, or
 * (for the shape alone) asking for a hint — so the answer is not in the browser before then.
 */
export interface TechniqueFiring {
  annotations: AnnotationSet;
  eliminations: CellChange[];
  placements: CellChange[];
  note?: string;
}

/** A practice board as a player is given it: the position, and nothing about the answer. */
export interface PracticeBoard {
  id: string;
  geometryId: string;
  values: string;
  /** The candidates, which the player gets as their own marks. */
  cells: CellState[];
  /** True when the technique places a value rather than removing candidates. */
  places: boolean;
}

export interface PracticeSet {
  technique: Technique;
  boards: PracticeBoard[];
}

/** One move on a practice board: a candidate rubbed out, or a value written in. */
export interface PracticeMove {
  cellId: number;
  symbol: string;
  kind: 'eliminate' | 'place';
}

/**
 * What a move amounted to. `Spotted` carries the patterns that make it; `NotThis` is a move this
 * technique does not make here; `Wrong` contradicts the solution.
 */
export interface PracticeVerdict {
  verdict: 'Spotted' | 'NotThis' | 'Wrong';
  firings: TechniqueFiring[];
}

/** Help short of the answer: the digits and the cells of a pattern, without what it proves. */
export interface PracticeHint {
  symbols: string[];
  shape: AnnotationSet;
}

// ---- signing in -------------------------------------------------------------------------------

/**
 * How an installation expects somebody to become a player.
 *
 * `code` is the real one: an address, a one-time code, and a session the browser holds as a cookie
 * it cannot read. `choose` is the household machine — a name picked from a list, accepted only by a
 * host started with `Auth:PlayerBypass`, which a published one refuses to start with.
 *
 * The app asks before it renders, because the two need different screens and guessing from a 401
 * would be inferring configuration from an error.
 */
export type SignInMode = 'code' | 'choose';

export interface Health {
  status: string;
  signIn: SignInMode;
  /**
   * The ASP.NET environment the host is running in — `Production` for the deployment, `Development`
   * for one somebody started by hand.
   *
   * A client cannot work this out for itself. Both dev servers proxy `/api` to whatever they were
   * pointed at, so the page is always same-origin and its url says nothing about where the answers
   * come from. This is the only thing that distinguishes the published backend from a local one,
   * and the player wears it as a badge so that "am I looking at the Pi's data?" is answerable at a
   * glance.
   *
   * Absent from a host built before this was reported, which reads as "no idea" rather than as
   * "local": crying wolf about the deployment would be worse than saying nothing.
   */
  environment?: string;
}

/** Asking for a one-time code. Always succeeds, whoever the address belongs to. */
export interface SignInRequest {
  email: string;
}

/** Offering the digits back. */
export interface VerifyRequest {
  email: string;
  code: string;
  /** What to call this device in the list it can be signed out from. */
  device?: string;
}

/**
 * A session, handed back once.
 *
 * The token is here for clients that are not browsers. A browser should ignore it and let the
 * cookie the same response set do the work: a token JavaScript can read is a token a cross-site
 * scripting bug can carry away.
 */
export interface Session {
  token: string;
  expiresAt: string;
  player: Player;
}

/** One device a player is signed in on, as it appears in their own list. */
export interface Device {
  id: number;
  label?: string;
  createdAt: string;
  lastSeenAt: string;
  expiresAt: string;
  /** Whether this is the device asking. The one nobody means to revoke. */
  current: boolean;
}
