import type {
  Account,
  AccountRequest,
  AccountUpdate,
  AnalysisResult,
  BuildRequest,
  BuildResult,
  BulkLabelResult,
  Collection,
  CollectionLabel,
  CollectionRequest,
  ComposedShapeRequest,
  CoopCell,
  CoopEvent,
  CoopGame,
  CoopHelpRequest,
  CoopInviteRequest,
  Device,
  Duel,
  DuelChallengeRequest,
  Friends,
  GenerationRequest,
  GenerationRun,
  Geometry,
  GeometryLabelRequest,
  GeometrySummary,
  GeometryUsage,
  Health,
  Hint,
  HintRequest,
  Job,
  LabelSeriesRequest,
  MovePuzzlesRequest,
  MovePuzzlesResult,
  Player,
  PlayerRelation,
  PlayerRequest,
  PlayerResult,
  Puzzle,
  PuzzleFilter,
  PuzzleLeaderboard,
  PuzzleLabelRequest,
  PuzzlePage,
  PracticeHint,
  PracticeMove,
  PracticeSet,
  PracticeVerdict,
  PuzzleRequest,
  RandomPuzzleFilter,
  PuzzleSummary,
  RatingRun,
  RecordSolveRequest,
  RestorePoint,
  SaveGameRequest,
  SavedGameState,
  SavedGameSummary,
  SavePuzzleRequest,
  SaveRestorePointRequest,
  ScanLabelRequest,
  ScannedPuzzle,
  ScanRequest,
  ScanResult,
  Session,
  SignInRequest,
  SolveResult,
  Strategy,
  Technique,
  TechniqueDetail,
  TechniqueFiring,
  VerifyRequest,
} from './types';

/** An error carrying the status and detail the API reported. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    detail: string,
  ) {
    super(detail || title);
    this.name = 'ApiError';
  }
}

export interface ClientOptions {
  /**
   * Where the API lives. Defaults to `/api`, which both dev servers proxy to the host, so nothing
   * has to be configured for local development.
   */
  baseUrl?: string;
  fetch?: typeof fetch;
}

/**
 * Typed access to the API host.
 *
 * Every method maps to one endpoint, except where slow work does not hide behind a long request:
 * `analyze` and `build` start a job and poll, because a human solve of a cross puzzle takes half a
 * minute and building one up from an empty board has no bound on it at all.
 */
export class ApiClient {
  private readonly baseUrl: string;
  private readonly doFetch: typeof fetch;

  /**
   * Who to say you are, on a host that is willing to be told.
   *
   * Development only, and only useful against a host started with `Auth:PlayerBypass` — which is
   * what `run_player_local.ps1` does and what the deployment refuses to start with. It is the old
   * "pick a profile like you would on a television" identity, carried in a header so that the
   * server can apply the same first-person rule to it as it does to a real session.
   *
   * A published host ignores this entirely: there, the session is a cookie the browser never sees
   * the inside of, and nothing a client asserts about who it is counts for anything.
   */
  playerId: string | null = null;

  constructor(options: ClientOptions = {}) {
    this.baseUrl = (options.baseUrl ?? '/api').replace(/\/$/, '');
    this.doFetch = options.fetch ?? globalThis.fetch.bind(globalThis);
  }

  // ---- signing in ---------------------------------------------------------------------------

  /**
   * Whether this installation wants an address and a code, or a name off a list.
   *
   * Asked before anything is rendered. The two need different screens, and a client that guessed
   * would be inferring configuration from a 401 - which is what an expired session looks like too.
   */
  health(): Promise<Health> {
    return this.get('/health');
  }

  /**
   * Asks for a one-time code.
   *
   * Answers the same way whatever happened: whether the address is known here, whether it has been
   * invited, and whether it has asked too often are one answer, because anything else is a way to
   * learn who plays here by typing addresses at it. So there is nothing to report back and nothing
   * for a caller to branch on - say "if that address plays here, a code is on its way" and mean it.
   */
  async requestCode(request: SignInRequest): Promise<void> {
    await this.send('POST', '/auth/request', request);
  }

  /**
   * Offers the digits back, and signs in if they are right.
   *
   * The response sets an HttpOnly cookie, which is what a browser should rely on; the `token` in
   * the body is for clients that have nowhere to keep a cookie. Throws `ApiError` with 400 when the
   * code is wrong, spent or expired - which are deliberately one message, for the same reason the
   * request above has one answer.
   */
  verify(request: VerifyRequest): Promise<Session> {
    return this.post('/auth/verify', request);
  }

  /**
   * Who this browser is signed in as, or null when it is nobody.
   *
   * Null rather than a throw for 401, because "not signed in" is the ordinary answer here and not an
   * error: it is the question the app asks on every load. Anything else still throws - a 500 is not
   * the same as a missing session, and quietly showing the sign-in screen for one would be a bug
   * that looks like a design.
   */
  async me(): Promise<Player | null> {
    try {
      return await this.get<Player>('/auth/me');
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) return null;
      throw err;
    }
  }

  /** Ends this session, both the row and the cookie. Neither alone is enough. */
  async signOut(): Promise<void> {
    await this.send('POST', '/auth/logout');
  }

  /** The devices this player is signed in on, newest first, with this one marked. */
  getDevices(): Promise<Device[]> {
    return this.get('/auth/sessions');
  }

  /** Signs one of this player's own devices out. Somebody else's id finds nothing. */
  async revokeDevice(id: number): Promise<void> {
    await this.send('DELETE', `/auth/sessions/${id}`);
  }

  // ---- geometries ---------------------------------------------------------------------------

  getGeometries(): Promise<GeometrySummary[]> {
    return this.get('/geometries');
  }

  getGeometry(id: string): Promise<Geometry> {
    return this.get(`/geometries/${encodeURIComponent(id)}`);
  }

  /**
   * How many puzzles are laid out on each shape, which is the one thing that says whether it can
   * still be rearranged or deleted. Every shape is listed, the built-in ones included — where a
   * shape came from is not a reason to freeze it, and one missing from here reads as free.
   */
  getGeometryUsage(): Promise<GeometryUsage[]> {
    return this.get('/geometries/usage');
  }

  /**
   * Stores a shape composed of one or more grids, and makes it selectable straight away — the
   * server registers it in the running catalogue as well as writing the row.
   */
  composeGeometry(request: ComposedShapeRequest): Promise<GeometrySummary> {
    return this.post('/geometries', request);
  }

  /**
   * Renames a shape — its name, its short name, and nothing else.
   *
   * The one edit every shape takes, the built-in ones included: a figure is what the solution is
   * tested against, and what it is called is nobody's business but the user's. A blank `abbreviation`
   * goes back to the one the shape implies.
   */
  renameGeometry(id: string, request: GeometryLabelRequest): Promise<GeometrySummary> {
    return this.send('PATCH', `/geometries/${encodeURIComponent(id)}`, request)
      .then((response) => response.json() as Promise<GeometrySummary>);
  }

  /**
   * Rearranges a shape nothing is laid out on yet — any shape, the built-in ones included. The id
   * does not change, so anything already naming the shape goes on meaning it; refused once puzzles
   * are stored against it, since a puzzle is a value string in cell-id order.
   */
  updateGeometry(id: string, request: ComposedShapeRequest): Promise<GeometrySummary> {
    return this.send('PUT', `/geometries/${encodeURIComponent(id)}`, request)
      .then((response) => response.json() as Promise<GeometrySummary>);
  }

  /**
   * Deletes a shape. Refused only while puzzles are stored against it.
   *
   * A deleted built-in comes back on the next server start: seeding them into a store that is
   * missing them is how a fresh database gets its shapes at all.
   */
  async deleteGeometry(id: string): Promise<void> {
    await this.send('DELETE', `/geometries/${encodeURIComponent(id)}`);
  }

  // ---- puzzles ------------------------------------------------------------------------------

  /** Fills in candidates and reports the solution state for a puzzle. */
  describe(request: PuzzleRequest): Promise<Puzzle> {
    return this.post('/puzzles', request);
  }

  /**
   * Brute-force solve. `maxSolutions` of 2 answers "is this proper?" without searching for every
   * solution of an ambiguous puzzle.
   */
  solve(request: PuzzleRequest, maxSolutions = 2): Promise<SolveResult> {
    return this.post(`/puzzles/solve?maxSolutions=${maxSolutions}`, request);
  }

  /**
   * Adds clues until the puzzle has exactly one solution, preferring the cells named in
   * `preferred`. Rejects a puzzle that has no solution at all — there is nothing to build on.
   *
   * A job, polled to completion. Tightening a nearly-proper puzzle takes a moment; building one up
   * from an empty board has no bound on it, and half a minute of an unstoppable request is the
   * thing this exists to avoid.
   *
   * @param signal Abort to stop the build. Unlike {@link analyze}, this stops the work too: the
   *   generator watches the token, so aborting cancels the job on the server rather than only
   *   walking away from it.
   */
  async build(
    request: BuildRequest,
    options: { intervalMs?: number; signal?: AbortSignal } = {},
  ): Promise<BuildResult> {
    const started = await this.startBuild(request);

    try {
      return await this.pollJob(started, (id) => this.getBuild(id), options);
    } catch (err) {
      // The abort came from here, so the job is still running on the server: stop it rather than
      // leaving a search nobody is waiting for to run to the end.
      if (err instanceof DOMException && err.name === 'AbortError') {
        await this.cancelBuild(started.id).catch(() => {
          /* the job may already have finished; the abort stands either way */
        });
      }
      throw err;
    }
  }

  /** Starts a build in the background. Use {@link build} unless you want the job itself. */
  startBuild(request: BuildRequest): Promise<Job<BuildResult>> {
    return this.post('/puzzles/build', request);
  }

  getBuild(jobId: string): Promise<Job<BuildResult>> {
    return this.get(`/builds/${encodeURIComponent(jobId)}`);
  }

  /**
   * Asks the server to stop a build, and reports it as it stands.
   *
   * The job is not over when this returns: it ends where the generator next looks at its token,
   * which is within one brute-force solve, and reports `Cancelled` then.
   */
  cancelBuild(jobId: string): Promise<Job<BuildResult>> {
    return this.send('DELETE', `/builds/${encodeURIComponent(jobId)}`)
      .then((response) => response.json() as Promise<Job<BuildResult>>);
  }

  /** The next deduction a person could make, or null when no technique applies. */
  async hint(request: HintRequest): Promise<Hint | null> {
    const response = await this.send('POST', '/puzzles/hint', request);
    return response.status === 204 ? null : ((await response.json()) as Hint);
  }

  // ---- analysis -----------------------------------------------------------------------------

  /** Starts a human solve in the background. */
  startAnalysis(request: PuzzleRequest): Promise<Job> {
    return this.post('/analysis', request);
  }

  getAnalysis(jobId: string): Promise<Job> {
    return this.get(`/analysis/${encodeURIComponent(jobId)}`);
  }

  /**
   * Runs a human solve to completion, polling until the job finishes.
   *
   * @param signal Abort to stop polling. The job itself keeps running on the server.
   */
  async analyze(
    request: PuzzleRequest,
    options: { intervalMs?: number; signal?: AbortSignal } = {},
  ): Promise<AnalysisResult> {
    return this.pollJob(await this.startAnalysis(request), (id) => this.getAnalysis(id), options);
  }

  /**
   * Polls a started job until it finishes, and unwraps what it found.
   *
   * Takes how to re-read the job rather than assuming one route, because the two queues answer on
   * different ones — a build and a human solve carry different results and are stopped differently.
   *
   * @param signal Abort to stop polling. Whether the work stops with it is the caller's business:
   *   {@link build} cancels the job, {@link analyze} cannot and does not pretend to.
   */
  private async pollJob<TResult>(
    started: Job<TResult>,
    reread: (jobId: string) => Promise<Job<TResult>>,
    { intervalMs = 400, signal }: { intervalMs?: number; signal?: AbortSignal } = {},
  ): Promise<TResult> {
    let job = started;

    while (job.status === 'Pending' || job.status === 'Running') {
      if (signal?.aborted) throw new DOMException('Cancelled', 'AbortError');
      await new Promise((resolve) => setTimeout(resolve, intervalMs));
      job = await reread(job.id);
    }

    if (job.status !== 'Succeeded' || !job.result) {
      throw new ApiError(500, 'The job did not finish', job.error ?? `Job ended as ${job.status}`);
    }
    return job.result;
  }

  // ---- stored puzzles -----------------------------------------------------------------------
  // A puzzle is addressed by its own id, not by a collection and an index, so a link keeps meaning
  // the same puzzle after a corpus is re-imported. Collection is one filter among several.

  getCollections(): Promise<Collection[]> {
    return this.get('/collections');
  }

  createCollection(request: CollectionRequest): Promise<Collection> {
    return this.post('/collections', request);
  }

  /** Renames a collection. Its id does not change — memberships and links name it. */
  renameCollection(id: string, request: CollectionRequest): Promise<Collection> {
    return this.send('PATCH', `/collections/${encodeURIComponent(id)}`, request)
      .then((response) => response.json() as Promise<Collection>);
  }

  /** Deletes a collection. The puzzles in it survive; only the membership goes. */
  async deleteCollection(id: string): Promise<void> {
    await this.send('DELETE', `/collections/${encodeURIComponent(id)}`);
  }

  /**
   * What the puzzles of a collection are called, and what is available under each name.
   *
   * The question a dated series is browsed by. Offering "the challenge of a day you pick, at a
   * difficulty you pick" needs to know which days exist and what each day holds *before* it offers
   * either, or it offers days with nothing behind them and difficulties that come back empty. The
   * puzzles nobody has named come back as one row with no `label`.
   *
   * Meant for a series, which is hundreds of puzzles. It groups the whole collection, so asking it
   * of the three-million-row corpus is a scan measured in seconds.
   */
  getCollectionLabels(collectionId: string): Promise<CollectionLabel[]> {
    return this.get(`/collections/${encodeURIComponent(collectionId)}/labels`);
  }

  /** Stores a puzzle in a collection. Saving the same grid twice is one puzzle, not two. */
  savePuzzle(collectionId: string, request: SavePuzzleRequest): Promise<PuzzleSummary> {
    return this.post(`/collections/${encodeURIComponent(collectionId)}/puzzles`, request);
  }

  getPuzzles(filter: PuzzleFilter = {}): Promise<PuzzlePage> {
    return this.get(`/puzzles${query(filter)}`);
  }

  getPuzzle(puzzleId: string): Promise<Puzzle> {
    return this.get(`/puzzles/${encodeURIComponent(puzzleId)}`);
  }

  /**
   * Names a stored puzzle, or clears the name it has by passing null or a blank string.
   *
   * Works on any puzzle, an imported one included — unlike renaming a collection, which the next
   * import would undo. The label is a column nothing but a person writes, and it is not part of the
   * content hash, so the puzzle keeps its id, its url and its ratings.
   */
  setPuzzleLabel(puzzleId: string, request: PuzzleLabelRequest): Promise<PuzzleSummary> {
    return this.send('PATCH', `/puzzles/${encodeURIComponent(puzzleId)}`, request)
      .then((response) => response.json() as Promise<PuzzleSummary>);
  }

  /**
   * Moves puzzles into `collectionId` out of another collection, or copies them in.
   *
   * A collection is not a folder, so this edits the filing and nothing about the puzzles: the same
   * ids, urls, labels and ratings wherever they end up. The target is the collection in the path
   * because it is the one being added to and the one that has to be writable; `request.from` says
   * where they are coming out of, and either `puzzleIds` or `matching` says which.
   *
   * Rejects a move *out of* a collection an importer owns — the next import would put them back —
   * so `copy: true` is the thing that can be done from one of those.
   */
  movePuzzles(collectionId: string, request: MovePuzzlesRequest): Promise<MovePuzzlesResult> {
    return this.post(`/collections/${encodeURIComponent(collectionId)}/members`, request);
  }

  /**
   * Names every puzzle in a collection that nobody has named yet, as a run of dates.
   *
   * The whole collection rather than a filtered view of it, and only the ones with no name: a
   * series is a series, and a name somebody typed is not a slot in one. Running it again after
   * adding more puzzles continues where you tell it to — nothing records that the labels already
   * there came from a series.
   */
  labelByDate(collectionId: string, request: LabelSeriesRequest): Promise<BulkLabelResult> {
    return this.post(`/collections/${encodeURIComponent(collectionId)}/labels`, request);
  }

  /**
   * Takes the names off everything a filter matches — what the listing is showing, rather than the
   * whole collection. Undoing a naming is a correction, and what you can see is what you meant.
   */
  async clearLabels(collectionId: string, filter: PuzzleFilter = {}): Promise<BulkLabelResult> {
    const { collection: _collection, page: _page, pageSize: _pageSize, ...rest } = filter;
    const response = await this.send(
      'DELETE', `/collections/${encodeURIComponent(collectionId)}/labels${query(rest)}`);

    return (await response.json()) as BulkLabelResult;
  }

  /**
   * Deletes a puzzle and everything stored about it — its ratings, and its place in every
   * collection. Refused for a puzzle an importer owns, since the next import would restore it.
   */
  async deletePuzzle(puzzleId: string): Promise<void> {
    await this.send('DELETE', `/puzzles/${encodeURIComponent(puzzleId)}`);
  }

  /**
   * One puzzle matching the filter, chosen by the server. Null when nothing matches.
   *
   * "Nothing matches" includes a bag whose every puzzle the filter excluded, which is a real
   * answer and not a failure: somebody who has played everything at that level has played
   * everything at that level, and the screen says so rather than handing back a repeat.
   */
  async getRandomPuzzle(filter: RandomPuzzleFilter = {}): Promise<Puzzle | null> {
    const response = await this.send('GET', `/puzzles/random${query(filter)}`);

    // the host answers an empty match with 204, which has no body to parse
    return response.status === 204 ? null : ((await response.json()) as Puzzle);
  }

  // ---- reference ----------------------------------------------------------------------------

  getStrategies(): Promise<Strategy[]> {
    return this.get('/strategies');
  }

  /**
   * Measures a stored puzzle and keeps the answer, so it shows a difficulty everywhere it is
   * listed. A job, for the same reason analysis is one: a 5-cross solve can take half a minute.
   */
  async rate(puzzleId: string, options: { intervalMs?: number; signal?: AbortSignal } = {}): Promise<AnalysisResult> {
    const started = await this.post<Job>(`/puzzles/${encodeURIComponent(puzzleId)}/rating`, {});
    return this.pollJob(started, (id) => this.getAnalysis(id), options);
  }

  // ---- rating the whole store ---------------------------------------------------------------

  /** What the rating pass is doing, or last did. */
  getRatingRun(): Promise<RatingRun> {
    return this.get('/rating/run');
  }

  /**
   * Starts rating everything without a current rating. Rejects if a run is already going.
   *
   * `workers` rates on fewer than every core, which is only worth asking for to leave the machine
   * usable for something else while a pass measured in days goes on.
   */
  startRatingRun(collectionId?: string, workers?: number): Promise<RatingRun> {
    const query = new URLSearchParams();
    if (collectionId) query.set('collection', collectionId);
    if (workers) query.set('workers', String(workers));

    return this.post(`/rating/run${query.size > 0 ? `?${query}` : ''}`, {});
  }

  /** Asks the run to stop after the puzzle in hand. What it rated is kept. */
  async stopRatingRun(): Promise<RatingRun> {
    const response = await this.send('DELETE', '/rating/run');
    return (await response.json()) as RatingRun;
  }

  // ---- making puzzles -----------------------------------------------------------------------
  // A run rather than a job with a result, and for the opposite reason rating is one: a target
  // difficulty is reached by generating puzzles and throwing away the ones that miss, so nothing
  // bounds how many attempts it takes. It stores what it finds as it finds it, so stopping keeps
  // everything made so far.

  /** What the generator is doing, or last did. */
  getGenerationRun(): Promise<GenerationRun> {
    return this.get('/generation/run');
  }

  /**
   * Starts making puzzles of a wanted difficulty, on every core unless told otherwise.
   *
   * Rejects while a run is already going, and rejects up front for an unknown shape, a word that is
   * not a difficulty, or a collection an importer owns — the three ways every puzzle it went on to
   * make would have failed to be stored.
   */
  startGeneration(request: GenerationRequest): Promise<GenerationRun> {
    return this.post('/generation/run', request);
  }

  /** Asks the run to stop. Each worker finishes the puzzle it is measuring. What it made is kept. */
  async stopGeneration(): Promise<GenerationRun> {
    const response = await this.send('DELETE', '/generation/run');
    return (await response.json()) as GenerationRun;
  }

  // ---- players ------------------------------------------------------------------------------
  // What somebody has achieved is a row, and so is the game they are part-way through: clearing
  // site data should not lose a year of solves or half an evening's grid, and one person on a phone
  // and a laptop is one person.

  /**
   * Who this player can see, with how many puzzles each has solved: themselves and their friends —
   * or, on a household machine where somebody is chosen off a list, everybody.
   */
  getPlayers(): Promise<Player[]> {
    return this.get('/players');
  }

  /** Adds a player. Rejects a name that collides with somebody already here. */
  createPlayer(request: PlayerRequest): Promise<Player> {
    return this.post('/players', request);
  }

  /**
   * What this player has solved, most recently finished first — for themselves or a friend. A
   * stranger's are refused.
   *
   * `collectionId` narrows it, which is what lets a listing mark the rows of one collection without
   * reading a whole career to do it.
   */
  getPlayerResults(playerId: string, collectionId?: string): Promise<PlayerResult[]> {
    const scope = collectionId ? `?collection=${encodeURIComponent(collectionId)}` : '';

    return this.get(`/players/${encodeURIComponent(playerId)}/results${scope}`);
  }

  /**
   * Everything this player and their friends have solved, in one list, each row naming its player
   * and the collections its puzzle is in. What the central leaderboard is built from; your own
   * circle only.
   */
  getCircleResults(playerId: string): Promise<PlayerResult[]> {
    return this.get(`/players/${encodeURIComponent(playerId)}/circle/results`);
  }

  /**
   * Records that a player finished a puzzle, and reports their record for it afterwards.
   *
   * Never destructive: the first solve writes the record and a later one is counted, and nothing
   * rewrites the first — that is the run that is compared.
   */
  recordSolve(playerId: string, request: RecordSolveRequest): Promise<PlayerResult> {
    return this.post(`/players/${encodeURIComponent(playerId)}/results`, request);
  }

  /**
   * The board this player put aside on a puzzle, or null when there is none.
   *
   * First-person: asking for somebody else's is refused, because a half-finished grid is nobody
   * else's business.
   */
  async getRestorePoint(playerId: string, puzzleId: string): Promise<RestorePoint | null> {
    const response = await this.send('GET', restorePoint(playerId, puzzleId));

    // the host answers "nothing saved" with 204, which has no body to parse
    return response.status === 204 ? null : ((await response.json()) as RestorePoint);
  }

  /** Puts a board aside on a puzzle, replacing whatever was kept there before. */
  saveRestorePoint(
    playerId: string,
    puzzleId: string,
    request: SaveRestorePointRequest,
  ): Promise<RestorePoint> {
    return this.send('PUT', restorePoint(playerId, puzzleId), request)
      .then((response) => response.json() as Promise<RestorePoint>);
  }

  /** Every game this player is part-way through, most recently started first. */
  getSavedGames(playerId: string): Promise<SavedGameSummary[]> {
    return this.get(`/players/${encodeURIComponent(playerId)}/games`);
  }

  /** The game this player is part-way through on a puzzle, whole, or null when there is none. */
  async getSavedGame(playerId: string, puzzleId: string): Promise<SavedGameState | null> {
    const response = await this.send('GET', savedGame(playerId, puzzleId));

    // the host answers "nothing saved" with 204, which has no body to parse
    return response.status === 204 ? null : ((await response.json()) as SavedGameState);
  }

  /**
   * Writes a game in progress down, replacing what was saved on that puzzle.
   *
   * `keepalive` lets the request outlive the page, which is what a save made as the tab is being
   * closed needs — the browser caps such a body at 64 KB, which a game is well inside.
   */
  async saveGame(
    playerId: string,
    puzzleId: string,
    request: SaveGameRequest,
    options: { keepalive?: boolean } = {},
  ): Promise<void> {
    await this.send('PUT', savedGame(playerId, puzzleId), request, options);
  }

  /** Throws a game in progress away. Nothing there is not an error. */
  async deleteGame(playerId: string, puzzleId: string): Promise<void> {
    await this.send('DELETE', savedGame(playerId, puzzleId));
  }

  // ---- scanned puzzles ----------------------------------------------------------------------
  // Puzzles read off paper, kept so that they can be played like any other. The server decides what
  // is kept: it computes the id, counts the solutions and rates the puzzle itself.

  /**
   * Keeps a puzzle this player scanned, credited to them if they are the first — or says which
   * library puzzle it already is. Refused (400) when the clues do not have exactly one solution,
   * whatever the scanner made of them.
   */
  keepScan(playerId: string, request: ScanRequest): Promise<ScanResult> {
    return this.post(`/players/${encodeURIComponent(playerId)}/scans`, request);
  }

  /** The puzzles this player and their friends have scanned, one row each, newest first. */
  getScans(playerId: string): Promise<ScannedPuzzle[]> {
    return this.get(`/players/${encodeURIComponent(playerId)}/scans`);
  }

  /** Names a scan in this player's own list, or clears the name. */
  async setScanLabel(playerId: string, puzzleId: string, request: ScanLabelRequest): Promise<void> {
    await this.send(
      'PATCH',
      `/players/${encodeURIComponent(playerId)}/scans/${encodeURIComponent(puzzleId)}`,
      request,
    );
  }

  /**
   * Takes a puzzle out of this player's Scanned list, with their game in progress and restore point
   * on it. The puzzle itself goes only once no friend has it too; solves of it are kept.
   */
  async deleteScan(playerId: string, puzzleId: string): Promise<void> {
    await this.send(
      'DELETE',
      `/players/${encodeURIComponent(playerId)}/scans/${encodeURIComponent(puzzleId)}`,
    );
  }

  // ---- friends ------------------------------------------------------------------------------
  // Who may see whose solves. A friendship is made by both people saying yes, and undone by either.

  /** Everybody this player is connected to: friends, and requests either way nobody has answered. */
  getFriends(playerId: string): Promise<Friends> {
    return this.get(`/players/${encodeURIComponent(playerId)}/friends`);
  }

  /**
   * The people a player could be looking for — part of a name, or a whole address — with where each
   * of them stands. An address only matches whole, and what comes back is a name.
   */
  searchPlayers(playerId: string, query: string): Promise<PlayerRelation[]> {
    return this.get(
      `/players/${encodeURIComponent(playerId)}/friends/search?q=${encodeURIComponent(query)}`,
    );
  }

  /** Asks somebody to be friends — or, when they have already asked, says yes. */
  requestFriend(playerId: string, otherId: string): Promise<PlayerRelation> {
    return this.send('PUT', friend(playerId, otherId))
      .then((response) => response.json() as Promise<PlayerRelation>);
  }

  /** Says no to a request, withdraws one, or ends a friendship. */
  async removeFriend(playerId: string, otherId: string): Promise<void> {
    await this.send('DELETE', friend(playerId, otherId));
  }

  // ---- playing together ---------------------------------------------------------------------
  // A multi-grid puzzle split between two friends, on one board the server keeps. Everything here
  // is first-person: the player in the url is the one asking, and a game is only there at all for
  // the two people in it.

  /** Every game together this player is in, asked or asking, the most recently changed first. */
  getCoopGames(playerId: string): Promise<CoopGame[]> {
    return this.get(coop(playerId));
  }

  /**
   * Asks a friend to solve a puzzle together, and makes the game — or hands back the one already
   * going, when the two of them are on this puzzle together already.
   */
  inviteCoop(playerId: string, request: CoopInviteRequest): Promise<CoopGame> {
    return this.post(coop(playerId), request);
  }

  /** One game together, whole. */
  getCoopGame(playerId: string, gameId: string): Promise<CoopGame> {
    return this.get(coop(playerId, gameId));
  }

  /**
   * Joins a game: says yes to being asked, or comes back to one this player left. For somebody
   * already in it, nothing changes.
   */
  joinCoop(playerId: string, gameId: string): Promise<CoopGame> {
    return this.send('PUT', coop(playerId, gameId))
      .then((response) => response.json() as Promise<CoopGame>);
  }

  /**
   * Declines, withdraws, or leaves part-way. The other player carries on, and this one can come
   * back with {@link joinCoop} while they do; the game ends only once both have left.
   */
  async leaveCoop(playerId: string, gameId: string): Promise<void> {
    await this.send('DELETE', coop(playerId, gameId));
  }

  /**
   * One move: the cells it changes, as each should stand afterwards. Answered with the change it
   * made, which the stream carries as well — whichever arrives first is the one that counts.
   */
  coopMove(playerId: string, gameId: string, cells: CoopCell[]): Promise<CoopEvent> {
    return this.post(`${coop(playerId, gameId)}/moves`, { cells });
  }

  /** Takes back this player's own last move — never the other player's. */
  coopUndo(playerId: string, gameId: string): Promise<CoopEvent> {
    return this.post(`${coop(playerId, gameId)}/undo`, {});
  }

  /** Counts help one of the two has had towards what the game has had. */
  coopHelp(playerId: string, gameId: string, request: CoopHelpRequest): Promise<CoopEvent> {
    return this.post(`${coop(playerId, gameId)}/help`, request);
  }

  /**
   * Follows a game as it happens: the whole game first, then every change, each handed to
   * `onEvent` as it arrives. Resolves when the server ends the stream — the game is over, or this
   * reader fell too far behind and has to start again — and rejects when it cannot be opened or
   * the connection drops. `signal` is how the caller stops following.
   *
   * Server-sent events read through `fetch` rather than `EventSource`, for one reason: an
   * `EventSource` cannot carry a header, and on a household machine `X-Player` is who you are.
   */
  followCoop(
    playerId: string,
    gameId: string,
    onEvent: (event: CoopEvent) => void,
    signal: AbortSignal,
  ): Promise<void> {
    return this.follow(`${coop(playerId, gameId)}/events`, onEvent, signal);
  }

  // ---- duels --------------------------------------------------------------------------------
  // Two friends racing on one puzzle, each on their own board, each seeing how full the other's is.
  // First-person like a game together: a duel is only there at all for the two people in it.

  /** Every duel this player has been in, open or over, the most recently made first. */
  getDuels(playerId: string): Promise<Duel[]> {
    return this.get(duels(playerId));
  }

  /**
   * Challenges a friend to race on a puzzle. Refused (409, with the reason) when either of them has
   * already solved or started it — or hands back the duel already open between them on it.
   */
  challenge(playerId: string, request: DuelChallengeRequest): Promise<Duel> {
    return this.post(duels(playerId), request);
  }

  /** One duel, whole. */
  getDuel(playerId: string, duelId: string): Promise<Duel> {
    return this.get(duels(playerId, duelId));
  }

  /**
   * Accepts a challenge, and sets the count going. Refused (409) — and the duel called off — when
   * either of them has solved or started the puzzle since it was made.
   */
  acceptDuel(playerId: string, duelId: string): Promise<Duel> {
    return this.send('PUT', duels(playerId, duelId))
      .then((response) => response.json() as Promise<Duel>);
  }

  /**
   * Declines, withdraws, or — once it has begun — forfeits. `keepalive` lets it outlive a page
   * being closed, which is one of the ways of leaving.
   */
  leaveDuel(playerId: string, duelId: string, options: { keepalive?: boolean } = {}): Promise<Duel> {
    return this.send('DELETE', duels(playerId, duelId), undefined, options)
      .then((response) => response.json() as Promise<Duel>);
  }

  /** This player's board as it stands. Answered with the duel, which says whether it won. */
  reportDuel(playerId: string, duelId: string, values: string): Promise<Duel> {
    return this.post(`${duels(playerId, duelId)}/board`, { values });
  }

  /** Follows a duel as it changes, each event the whole duel. See {@link followCoop}. */
  followDuel(
    playerId: string,
    duelId: string,
    onEvent: (duel: Duel) => void,
    signal: AbortSignal,
  ): Promise<void> {
    return this.follow(`${duels(playerId, duelId)}/events`, onEvent, signal);
  }

  /**
   * Reads a stream of server-sent events, handing each one's JSON to `onEvent` as it arrives.
   * Resolves when the server ends the stream and rejects when it cannot be opened or the connection
   * drops.
   */
  private async follow<T>(path: string, onEvent: (event: T) => void, signal: AbortSignal): Promise<void> {
    const headers: Record<string, string> = { Accept: 'text/event-stream' };
    if (this.playerId) headers['X-Player'] = this.playerId;

    const response = await this.doFetch(`${this.baseUrl}${path}`, {
      method: 'GET',
      headers,
      credentials: 'include',
      signal,
    });

    if (!response.ok) throw await problem(response);
    if (!response.body) return;

    const reader = response.body.getReader();
    const decoder = new TextDecoder();
    let buffered = '';

    for (;;) {
      const { done, value } = await reader.read();
      if (done) return;

      buffered += decoder.decode(value, { stream: true }).replace(/\r\n?/g, '\n');

      // An event ends at a blank line. What is after the last one is the start of the next, and
      // waits for the rest of it.
      let end = buffered.indexOf('\n\n');
      while (end >= 0) {
        const block = buffered.slice(0, end);
        buffered = buffered.slice(end + 2);

        // `:` lines are the comments the stream keeps itself alive with
        const data = block
          .split('\n')
          .filter((line) => line.startsWith('data:'))
          .map((line) => line.slice(5).replace(/^ /, ''))
          .join('\n');

        if (data) onEvent(JSON.parse(data) as T);

        end = buffered.indexOf('\n\n');
      }
    }
  }

  // ---- accounts -----------------------------------------------------------------------------
  // The same rows as the players above, seen from the other side: who may sign in, with what
  // address, and what they may do. Only the builder asks these.

  /** Everybody, with their address, their permissions and whether they can sign in. */
  getAccounts(): Promise<Account[]> {
    return this.get('/accounts');
  }

  /**
   * Adds somebody. With an address they can sign in; without one they are a household player.
   *
   * Rejects an address somebody already has — the same mailbox spelt differently is the same
   * mailbox — and a name that is empty.
   */
  createAccount(request: AccountRequest): Promise<Account> {
    return this.post('/accounts', request);
  }

  /**
   * Changes somebody. Only the fields given are written.
   *
   * Rejects the change that would leave the installation with nobody able to administer it, which
   * can otherwise only be repaired by hand on the Pi.
   */
  updateAccount(id: string, request: AccountUpdate): Promise<Account> {
    return this.send('PATCH', `/accounts/${encodeURIComponent(id)}`, request)
      .then((response) => response.json() as Promise<Account>);
  }

  /** How one puzzle has gone for this player and their friends, quickest first solve first. */
  getLeaderboard(puzzleId: string): Promise<PuzzleLeaderboard> {
    return this.get(`/puzzles/${encodeURIComponent(puzzleId)}/leaderboard`);
  }

  /** Every technique, easiest first, with its prose and how many examples ship for it. */
  getTechniques(): Promise<Technique[]> {
    return this.get('/techniques');
  }

  /** One technique and its worked examples. */
  getTechnique(slug: string): Promise<TechniqueDetail> {
    return this.get(`/techniques/${encodeURIComponent(slug)}`);
  }

  /** A technique's practice boards, without their answers. */
  getPractice(slug: string): Promise<PracticeSet> {
    return this.get(`/techniques/${encodeURIComponent(slug)}/practice`);
  }

  /**
   * Judges one move on a practice board. The answer stays on the server until it is earned: a
   * spotted move comes back with the pattern that makes it, and nothing else does.
   */
  checkPractice(slug: string, boardId: string, move: PracticeMove): Promise<PracticeVerdict> {
    return this.post(`${practiceBoard(slug, boardId)}/check`, move);
  }

  /** The digits and the cells of one pattern on a practice board, without what it proves. */
  getPracticeHint(slug: string, boardId: string): Promise<PracticeHint> {
    return this.get(`${practiceBoard(slug, boardId)}/hint`);
  }

  /** Every place the technique applies on a practice board — giving up, in other words. */
  getPracticeAnswer(slug: string, boardId: string): Promise<TechniqueFiring[]> {
    return this.get(`${practiceBoard(slug, boardId)}/answer`);
  }

  // ---- plumbing -----------------------------------------------------------------------------

  private async get<T>(path: string): Promise<T> {
    const response = await this.send('GET', path);
    return (await response.json()) as T;
  }

  private async post<T>(path: string, body: unknown): Promise<T> {
    const response = await this.send('POST', path, body);
    return (await response.json()) as T;
  }

  private async send(
    method: string,
    path: string,
    body?: unknown,
    options: { keepalive?: boolean } = {},
  ): Promise<Response> {
    const headers: Record<string, string> = {};

    if (body !== undefined) headers['Content-Type'] = 'application/json';
    if (this.playerId) headers['X-Player'] = this.playerId;

    const response = await this.doFetch(this.baseUrl + path, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      ...(options.keepalive ? { keepalive: true } : {}),

      // The session is an HttpOnly cookie, so this is how it travels. Same-origin would send it
      // anyway — which is every deployed case, since both UIs are served from the API's own origin
      // — but a UI pointed straight at another host is a thing people do while developing, and
      // there the default would quietly drop it.
      credentials: 'include',
    });

    if (!response.ok) throw await problem(response);

    return response;
  }
}

/**
 * What went wrong, as the host's problem document says it — or as the status text says it, when the
 * response is not JSON at all (a proxy error, say).
 */
async function problem(response: Response): Promise<ApiError> {
  let title = response.statusText;
  let detail = '';
  try {
    const document = (await response.json()) as { title?: string; detail?: string };
    title = document.title ?? title;
    detail = document.detail ?? '';
  } catch {
    /* not a problem document */
  }
  return new ApiError(response.status, title, detail);
}

/**
 * A filter as a query string, leaving out what was not asked for. Returns an empty string when
 * nothing was.
 */
function query(filter: PuzzleFilter | RandomPuzzleFilter): string {
  const parts = Object.entries(filter)
    // An empty array is nothing to say, the same as an absent value: `exclude=` would otherwise
    // go out on every draw made before anything had been played.
    .filter(([, value]) => value !== undefined && value !== null && value !== '')
    .filter(([, value]) => !Array.isArray(value) || value.length > 0)
    // A list goes as one comma-separated parameter rather than as a repeated key: these arrive in
    // their dozens, and the host reads them back the same way.
    .map(([key, value]) => `${key}=${encodeURIComponent(Array.isArray(value) ? value.join(',') : String(value))}`);

  return parts.length === 0 ? '' : `?${parts.join('&')}`;
}

/** The path of one practice board. */
function practiceBoard(slug: string, boardId: string): string {
  return `/techniques/${encodeURIComponent(slug)}/practice/${encodeURIComponent(boardId)}`;
}

/** The path of one player's game in progress on one puzzle. */
function savedGame(playerId: string, puzzleId: string): string {
  return `/players/${encodeURIComponent(playerId)}/games/${encodeURIComponent(puzzleId)}`;
}

/** The path of one player's side of a friendship with another. */
function friend(playerId: string, otherId: string): string {
  return `/players/${encodeURIComponent(playerId)}/friends/${encodeURIComponent(otherId)}`;
}

/** The path of one player's restore point on one puzzle. */
function restorePoint(playerId: string, puzzleId: string): string {
  return `/players/${encodeURIComponent(playerId)}/restore-points/${encodeURIComponent(puzzleId)}`;
}

/** The path of a player's games together, or of one of them. */
function coop(playerId: string, gameId?: string): string {
  const games = `/players/${encodeURIComponent(playerId)}/coop`;
  return gameId === undefined ? games : `${games}/${encodeURIComponent(gameId)}`;
}

/** The path of a player's duels, or of one of them. */
function duels(playerId: string, duelId?: string): string {
  const all = `/players/${encodeURIComponent(playerId)}/duels`;
  return duelId === undefined ? all : `${all}/${encodeURIComponent(duelId)}`;
}

/** A client pointed at the dev server's `/api` proxy. */
export const api = new ApiClient();
