namespace SudokuLib.Api.Contracts;

/// <summary>
/// State of a cell in a puzzle.
/// </summary>
/// <param name="Id">Cell id, matching <see cref="CellLayoutDto.Id"/>.</param>
/// <param name="Value">The symbol the cell holds, or null when the cell is empty.</param>
/// <param name="Given">Whether the value is a clue that came with the puzzle rather than one that
/// was entered or deduced.</param>
/// <param name="Candidates">Remaining pencil marks, empty when the cell has a value.</param>
public record CellStateDto(int Id, string? Value, bool Given, IReadOnlyList<string> Candidates);

/// <summary>
/// A puzzle: which geometry it uses, what is in it, and what is known about it.
/// </summary>
/// <param name="GeometryId">Id of the geometry, resolvable through the geometry catalogue.</param>
/// <param name="Name">Free-form name, e.g. the file a puzzle was loaded from.</param>
/// <param name="Values">The compact interchange form: one character per cell in cell-id order,
/// <c>0</c> for an empty cell. This is the format the core reads and writes and the format the
/// bundled puzzle files use.</param>
/// <param name="Cells">Per-cell detail including candidates. Omitted by endpoints that only need
/// to move values around.</param>
/// <param name="State">One of <c>Open</c>, <c>Solved</c>, <c>Invalid</c>, <c>Unkown</c>.</param>
/// <param name="Givens">Ids of the cells that are clues.</param>
/// <param name="Rating">
/// What the engine measured, when this puzzle came out of the store. Null for one built from a
/// value string, which has no identity to have been rated under.
/// </param>
/// <param name="SourceDifficulty">
/// The label the corpus this came from claimed. Untrusted and not comparable with
/// <paramref name="Rating"/>, which is what this engine measured. Carried on an opened puzzle for
/// the same reason it is carried in a listing: most of a three-million-puzzle store has no
/// measurement yet, and the claim is the only thing there is to say about one of those.
/// </param>
/// <param name="Id">
/// The puzzle's public id, when it came out of the store. Null for one built from a value string,
/// which has no identity.
/// <para>
/// Carried because an opened puzzle has to be able to say which puzzle it is: recording that
/// somebody solved it names it by this. The clients used to track the id alongside the puzzle
/// rather than in it, which worked only for as long as the puzzle never travelled anywhere on its
/// own.
/// </para>
/// </param>
/// <param name="Label">
/// What a person called this puzzle, or null if nobody has. Shown wherever its id would otherwise
/// be. Null for a puzzle built from a value string, which is not stored and so has nothing to have
/// been called.
/// </param>
/// <param name="CreatedAt">
/// When the puzzle entered the store, or null for one built from a value string. Not when it was
/// composed or generated, which nothing records — it is the age of the row.
/// </param>
public record PuzzleDto(
    string GeometryId,
    string Name,
    string Values,
    string State,
    IReadOnlyList<int> Givens,
    IReadOnlyList<CellStateDto>? Cells = null,
    RatingDto? Rating = null,
    string? SourceDifficulty = null,
    string? Label = null,
    DateTimeOffset? CreatedAt = null,
    string? Id = null);

/// <summary>
/// Request to build a puzzle from a geometry and a value string.
/// </summary>
public record PuzzleRequestDto(string GeometryId, string Values, string? Name = null);

/// <summary>
/// Asking for a hint on a board in progress: the values and the pencil marks the player has
/// written, because a hint worked out from the values alone re-derives every candidate and so
/// "finds" eliminations the player made long ago.
/// </summary>
/// <param name="Values">The board as it stands, in the form of <see cref="PuzzleDto.Values"/>.</param>
/// <param name="Clues">The puzzle as it was given. What the board and the marks are checked against
/// before anything is reasoned from them; without it they are taken on trust.</param>
/// <param name="Marks">One entry per cell in cell-id order, holding the symbols the player has
/// marked there. An empty entry is a cell they have not written anything in, and is left to the
/// engine's candidates. Null means no marks at all.</param>
public record HintRequestDto(
    string GeometryId,
    string Values,
    string? Clues = null,
    IReadOnlyList<string>? Marks = null);

/// <summary>
/// What a hint has to say. At most one of the three is filled: a board with a wrong value on it is
/// told that first, because every candidate around it is derived from it; then marks that have
/// lost the answer; and only a board with neither gets a deduction, since reasoning from a broken
/// board proves things that are not true.
/// </summary>
/// <param name="Step">The next deduction, made from the player's own marks.</param>
/// <param name="WrongValues">Cells holding a value the solution does not.</param>
/// <param name="MissingCandidates">Cells whose marks no longer include the answer. Only the cell is
/// named: the missing symbol <i>is</i> the answer.</param>
/// <param name="Pattern">The premise behind <paramref name="Step"/> — the cells, candidates, houses
/// and links the technique argued from, in the roles a worked example uses. Sent with the step
/// rather than asked for again, so showing it costs the player nothing a second request would
/// have to be counted for. Null with no step, or for a technique that reports no evidence.</param>
/// <param name="Note">The argument in a sentence, as the technique puts it, when it does.</param>
public record HintDto(
    SolveStepDto? Step,
    IReadOnlyList<int> WrongValues,
    IReadOnlyList<int> MissingCandidates,
    AnnotationSetDto? Pattern = null,
    string? Note = null);

/// <summary>
/// One deduction: a strategy fired and changed one or more cells.
/// </summary>
/// <param name="Index">0-based position in the solve path.</param>
/// <param name="Strategy">Display name of the technique.</param>
/// <param name="Level">Difficulty level the technique belongs to.</param>
/// <param name="Type"><c>Cell</c> when the step places a value, <c>PencilMark</c> when it
/// eliminates candidates.</param>
/// <param name="Changes">The cells the step touched and the symbols involved. For a
/// <c>Cell</c> step that is the value placed; for a <c>PencilMark</c> step, the candidates
/// removed.</param>
public record SolveStepDto(
    int Index,
    string Strategy,
    string Level,
    int Priority,
    string Type,
    IReadOnlyList<CellChangeDto> Changes);

/// <param name="CellId">Cell id, matching <see cref="CellLayoutDto.Id"/>.</param>
public record CellChangeDto(int CellId, string CellName, IReadOnlyList<string> Symbols);

/// <summary>
/// What the human solver had to use to get through a puzzle.
/// </summary>
/// <param name="Level">What to call the puzzle: the harder of the level its techniques demand and
/// the level its effort demands. This is what the label is written from.</param>
/// <param name="MaxLevel">Hardest technique level the solve required, or <c>Undefined</c> if the
/// puzzle needed nothing at all.</param>
/// <param name="Solved">Whether the human solver finished the puzzle.</param>
/// <param name="BacktrackCount">How often the solver had to guess. A puzzle needing this is
/// labelled <c>machine</c> in the bundled corpus.</param>
/// <param name="StepCount">Number of changed cells in the path.</param>
/// <param name="Metrics">The numbers behind the level.</param>
/// <param name="StrategyCounts">How many cells each technique changed, highest first.</param>
public record DifficultyDto(
    string Level,
    string MaxLevel,
    bool Solved,
    int BacktrackCount,
    int StepCount,
    SolveMetricsDto Metrics,
    IReadOnlyDictionary<string, int> StrategyCounts);

/// <summary>
/// How hard a solve was, in numbers rather than in one word.
/// <para>
/// The hardest technique a solve needed is one fact about it, and the numbers beside it say what
/// that one word cannot: against the four bundled OpenSudoku collections the level ranks their own
/// easy-to-very-hard ordering at a Spearman correlation of 0.674, where the total score manages
/// 0.83 and the effort 0.84. See <c>SolveMetrics</c> for what each of these predicts and how well.
/// </para>
/// </summary>
/// <param name="MaxScore">Score of the hardest technique needed, on the catalogue's 4–500 scale.</param>
/// <param name="TotalScore">Every deduction's score added up — the whole cost of the solve.</param>
/// <param name="DeductionCount">Deductions in the solve, as opposed to changed cells.</param>
/// <param name="Effort">Mean score per deduction. Size-independent, unlike the total.</param>
/// <param name="TechniqueCount">How many different techniques the solve needed.</param>
/// <param name="LongestEliminationRun">Longest run of deductions that placed nothing.</param>
/// <param name="FirstMoveScore">Score of the technique the solve opened with.</param>
/// <param name="FirstPlacementScore">Hardest technique needed to place the first value.</param>
/// <param name="CellsLeft">
/// How many cells the solve left empty — 0 when it finished, and null for a rating measured before
/// this was recorded. This is what orders solves that did not finish;
/// <paramref name="TotalScore"/> cannot, because on one of those it is the sum over the deductions
/// that happened and so measures how far the catalogue got rather than how hard the puzzle is.
/// </param>
/// <param name="MeanOptions">
/// Mean number of ways forward over the solve's opening, or null when nothing measured it —
/// measuring roughly doubles the cost of a solve, so most ratings do not carry it.
/// </param>
/// <param name="MinOptions">Fewest ways forward any one position offered, or null.</param>
/// <param name="ForcedStepCount">Positions offering exactly one way forward, or null.</param>
public record SolveMetricsDto(
    int MaxScore,
    int TotalScore,
    int DeductionCount,
    double Effort,
    int TechniqueCount,
    int LongestEliminationRun,
    int FirstMoveScore,
    int FirstPlacementScore,
    double? MeanOptions,
    int? MinOptions,
    int? ForcedStepCount,
    int? CellsLeft = null);

/// <summary>
/// Result of a brute-force solve.
/// </summary>
/// <param name="SolutionCount">Number of solutions found, capped by the request's limit. 0 means
/// the puzzle is unsolvable, 1 means it is proper, more than 1 means it is ambiguous.</param>
/// <param name="Values">The solved grid, or the untouched input when there was no solution.</param>
/// <param name="Iterations">Search iterations the solver used — a rough cost measure.</param>
/// <param name="ElapsedMs">Wall-clock time.</param>
public record SolveResultDto(
    int SolutionCount,
    string Values,
    string State,
    ulong Iterations,
    double ElapsedMs);

/// <summary>
/// Result of a human solve: the same puzzle plus how it was reached.
/// </summary>
public record AnalysisResultDto(
    PuzzleDto Puzzle,
    DifficultyDto Difficulty,
    IReadOnlyList<SolveStepDto> Path,
    double ElapsedMs);

/// <summary>
/// A solving technique the core knows about.
/// </summary>
/// <param name="Slug">Stable url-safe id, e.g. <c>x-wing</c>. Pinned in
/// <c>TechniqueCatalogue</c> rather than derived from <paramref name="Name"/>, so that renaming a
/// technique does not break links to its explanation page.</param>
public record StrategyDto(
    string Slug,
    string Name,
    string Level,
    int Priority,
    string Type,
    bool RequiresUniqueSolution);

/// <summary>
/// A named set of stored puzzles.
/// <para>
/// A collection used to be a folder, which is why this once had to report whether its files were
/// present. Membership is a table now, so a collection either holds puzzles or does not, and the
/// count says which.
/// </para>
/// </summary>
/// <param name="Editable">
/// Whether a person may rename this collection, delete it, or save puzzles into it. False for
/// anything an importer owns: a corpus collection's name is a consequence of what was imported, and
/// a rename would either be undone by the next import or fight with it.
/// </param>
public record CollectionDto(string Id, string Name, string? Description, int Count, bool Editable);

/// <summary>
/// What the engine made of a puzzle.
/// </summary>
/// <param name="Level">What the puzzle is called: the harder of the level its techniques demand and
/// the level its effort demands.</param>
/// <param name="MaxLevel">Hardest technique level the solve needed, on its own.</param>
/// <param name="Label">The familiar shorthand: <c>expert</c>, <c>expert+</c>, <c>machine</c>.</param>
/// <param name="Metrics">The numbers the level was written from, or null for a rating measured
/// before they existed.</param>
/// <param name="Current">
/// Whether this was measured against the technique catalogue the running build has, and against the
/// definition of the metrics it uses. A rating from an older catalogue is shown as what it is rather
/// than passed off as current — which is precisely what a difficulty baked into a file name could
/// not do.
/// </param>
/// <param name="StrategyCounts">
/// How often each technique fired, highest first, or null in a listing. Stored since the rating was,
/// and worth handing back: it is most of what <see cref="DifficultyDto"/> reports, so a puzzle
/// opened from the library can show what it cost without solving it again.
/// </param>
/// <param name="ElapsedMs">Wall-clock time the measured solve took, or null in a listing.</param>
/// <param name="RatedAt">When the measurement was taken, or null in a listing.</param>
/// <param name="StrategyApplications">
/// How often each technique was applied — a placement once per value, an elimination once per time
/// the solver turned to it — or null in a listing and for a rating measured before this was kept.
/// <see cref="StrategyCounts"/> counts changed cells instead, which weighs a technique by how much
/// it cleared.
/// </param>
public record RatingDto(
    string Level,
    string MaxLevel,
    string Label,
    bool Solved,
    int BacktrackCount,
    int StepCount,
    SolveMetricsDto? Metrics,
    bool Current,
    IReadOnlyDictionary<string, int>? StrategyCounts = null,
    double? ElapsedMs = null,
    DateTimeOffset? RatedAt = null,
    IReadOnlyDictionary<string, int>? StrategyApplications = null);

/// <summary>
/// One puzzle in a listing, without its cells.
/// </summary>
/// <param name="Id">Public id, stable across re-imports. This is what urls use.</param>
/// <param name="SourceDifficulty">
/// The label the corpus this came from claimed. Untrusted and not comparable with
/// <paramref name="Rating"/>, which is what this engine measured.
/// </param>
/// <param name="Label">
/// What a person called this puzzle, or null if nobody has. A listing shows it in place of
/// <paramref name="Id"/>, which is a content hash and says nothing about the puzzle.
/// </param>
/// <param name="CreatedAt">When the row was written.</param>
public record PuzzleSummaryDto(
    string Id,
    string? Name,
    string PuzzleTypeId,
    string GeometryId,
    int GivenCount,
    string? SourceDifficulty,
    RatingDto? Rating,
    string? Label = null,
    DateTimeOffset? CreatedAt = null);

/// <summary>
/// One page of a puzzle listing, plus how many there are in total.
/// </summary>
public record PuzzlePageDto(
    IReadOnlyList<PuzzleSummaryDto> Puzzles,
    int Total,
    int Page,
    int PageSize);

/// <summary>
/// A stored puzzle reduced to what batch work needs: which puzzle, what shape, and its clues.
/// </summary>
public record PuzzleValuesDto(string Id, string GeometryId, string Values);

/// <summary>
/// What to look for when listing puzzles. Every filter is optional and they combine with and.
/// </summary>
/// <param name="Difficulty">
/// A rating level (<c>beginner</c>…<c>expert</c>), or <c>machine</c> for the puzzles the human
/// solver could not finish. Matched against the rating from the current catalogue only.
/// </param>
/// <param name="MinTotalScore">
/// Lowest total score to accept — every deduction of the measured solve added up, the number
/// <see cref="SolveMetricsDto.TotalScore"/> reports. Matched against the current catalogue only, for
/// the same reason <paramref name="Difficulty"/> is.
/// </param>
/// <param name="MaxTotalScore">Highest total score to accept.</param>
/// <param name="Sort">
/// What to order the page by: <c>label</c> (the default — what the puzzle is called, with the
/// unnamed last in insertion order), <c>id</c> (insertion order), <c>created</c>, <c>givens</c>,
/// <c>difficulty</c>, <c>totalScore</c>, <c>maxScore</c>, <c>deductions</c> or <c>cellsLeft</c>.
/// Every ordering is tie-broken by insertion order, so paging is stable however many rows share a
/// value.
/// <para>
/// The four that read a rating only reach the puzzles that have a current one — ordering by a
/// measurement cannot place the unmeasured, and <see cref="PuzzlePageDto.Total"/> says so. The
/// three that read a <i>cost</i> go further and only reach the solves that finished, which is the
/// rule <paramref name="MinTotalScore"/> follows for the same reason. <c>cellsLeft</c> is the
/// exception: it exists for the solves that did not.
/// </para>
/// </param>
/// <param name="Descending">Order the other way. Unknown values stay last either way.</param>
/// <remarks>
/// A score bound only asks about puzzles the solver finished. On one it did not, the total is the
/// sum over the deductions it managed before stopping, which is how far it got rather than what the
/// puzzle costs — so matching those against a cost would put one of the hardest puzzles in the
/// store in the same band as an ordinary one. Ask for them with <c>difficulty=machine</c>, which
/// cannot be combined with a score bound.
/// </remarks>
/// <param name="Labelled">
/// Only the puzzles somebody has named (true) or has not (false). Not offered on the listing route
/// — the label ordering already brings the named to the front — but the halving the bulk labelling
/// operations are built on.
/// </param>
/// <param name="Label">
/// Only the puzzles called exactly this. What addresses one entry of a dated series: the daily
/// challenge of a day is that collection filtered to that day's label, and
/// <see cref="CollectionLabelDto"/> is how a client learns which labels there are.
/// </param>
/// <param name="LearningSlugs">
/// Techniques the player is learning: a match has to have needed at least one of them. Empty or
/// null asks nothing, and the two slug lists are only meaningful together.
/// </param>
/// <param name="KnownSlugs">
/// Techniques the player already has. A match may use these and the ones being learnt, and nothing
/// else — which is the half that does the work, because a puzzle needing an X-Wing is common and
/// one needing an X-Wing and nothing unfamiliar is not.
/// </param>
/// <param name="ExcludePuzzleIds">
/// Public ids to leave out. The one part of a filter that subtracts, and the one whose set is not
/// a fact about the store: "not one I have already had" is what a player and their browser know,
/// and neither has a column here.
/// <para>
/// Meant for the random route, where it is the difference between a bag to draw from and a bag
/// that keeps handing back the same puzzle. It is honoured on the listing too — one filter, one
/// meaning — but a listing that hid rows is a page whose total does not match what is on it, so
/// nothing asks for that.
/// </para>
/// </param>
public record PuzzleFilterDto(
    string? CollectionId = null,
    string? PuzzleTypeId = null,
    string? GeometryId = null,
    string? Difficulty = null,
    int? MinTotalScore = null,
    int? MaxTotalScore = null,
    int Page = 1,
    int PageSize = 50,
    string? Sort = null,
    bool Descending = false,
    bool? Labelled = null,
    string? Label = null,
    IReadOnlyCollection<string>? ExcludePuzzleIds = null,
    IReadOnlyCollection<string>? LearningSlugs = null,
    IReadOnlyCollection<string>? KnownSlugs = null);

/// <summary>
/// One name given to the puzzles of a collection, and what can be had under it.
/// <para>
/// A collection whose puzzles are named for dates is a series, and a client that wants to offer
/// "this week's clover, at a difficulty you can actually get" has two questions: which days exist,
/// and what is behind each of them. Both are answered here, in one round trip, so that neither has
/// to be guessed at from a calendar or discovered by asking for a puzzle and being told there is
/// none.
/// </para>
/// </summary>
/// <param name="Label">
/// What the puzzles are called, or null for the ones nobody has named. The unnamed are one group
/// rather than left out: a collection with no series in it is still a collection, and its
/// difficulties are still worth knowing.
/// </param>
/// <param name="Count">How many puzzles of the collection carry this label.</param>
/// <param name="Difficulties">
/// The difficulty words available under it, in the vocabulary
/// <see cref="PuzzleFilterDto.Difficulty"/> takes, easiest first — so an offer built from this is
/// an offer that can be met. Measured by the current technique catalogue only, which is why a
/// puzzle nothing has measured lately adds to <paramref name="Count"/> and to nothing here.
/// </param>
public record CollectionLabelDto(string? Label, int Count, IReadOnlyList<string> Difficulties);

/// <summary>
/// Creating or renaming a collection.
/// </summary>
/// <param name="Id">
/// Url-safe id. Only meaningful when creating; a rename never moves a collection to a new id,
/// because every link and every membership row names it. Derived from the name when omitted.
/// </param>
public record CollectionRequestDto(string Name, string? Id = null, string? Description = null);

/// <summary>
/// Saving a puzzle laid out in the builder into a collection.
/// </summary>
public record SavePuzzleRequestDto(string GeometryId, string Values, string? Name = null);

/// <summary>
/// Asking for a puzzle with more than one solution to be given clues until it has exactly one.
/// </summary>
/// <param name="Preferred">
/// Cell ids to fill before any others are considered. A hint about where the new clues should go,
/// not a requirement that all of them get one: the search stops as soon as the puzzle is proper,
/// which may be part-way through this list.
/// </param>
public record BuildRequestDto(
    string GeometryId,
    string Values,
    string? Name = null,
    IReadOnlyList<int>? Preferred = null);

/// <summary>
/// What building produced.
/// </summary>
/// <param name="AddedClues">How many clues had to be added. Zero when it was already proper.</param>
public record BuildResultDto(PuzzleDto Puzzle, int AddedClues, double ElapsedMs);

/// <summary>
/// Naming a stored puzzle, or clearing the name it has.
/// </summary>
/// <param name="Label">
/// What to call it. Null or blank removes the label, which then falls back to the id everywhere it
/// was shown.
/// <para>
/// Allowed on any puzzle, an imported one included — unlike renaming a collection, which an
/// importer would undo. Nothing but a person writes this column, so there is nothing to undo it.
/// </para>
/// </param>
public record PuzzleLabelRequestDto(string? Label);

/// <summary>
/// How a run of dates is spelled out, for naming a collection a puzzle at a time.
/// </summary>
public enum LabelSeriesDto
{
    /// <summary>One puzzle per day, as <c>2026-03-14</c>.</summary>
    Daily,

    /// <summary>One puzzle per week, named for the day it starts on, as <c>2026-03-14</c>.</summary>
    Weekly,

    /// <summary>One puzzle per month, as <c>2026 March</c> — the month spelled out, not a number.</summary>
    Monthly
}

/// <summary>
/// Naming every puzzle in a collection that nobody has named yet, as a run of dates.
/// </summary>
/// <param name="Scheme">One of <see cref="LabelSeriesDto"/>, case-insensitively.</param>
/// <param name="Start">
/// The date the first of them gets. The rest follow in stored order, which is the order they were
/// made in — so a collection filled by one generating run comes out in the order the run made it.
/// </param>
public record LabelSeriesRequestDto(string Scheme, DateOnly Start);

/// <summary>
/// Moving puzzles from one collection into another, or copying them there.
/// </summary>
/// <param name="From">
/// The collection they are in now. Only puzzles actually in it are touched, which is what stops a
/// stale id from quietly adding some unrelated puzzle to the target.
/// </param>
/// <param name="PuzzleIds">
/// The puzzles to move, by public id. Give this <i>or</i> <paramref name="Matching"/>: one is
/// "these ones", the other is "everything the listing is showing", and they are the two ways
/// somebody asks for this.
/// </param>
/// <param name="Matching">
/// A filter over <paramref name="From"/> instead of a list. Its own collection and paging are
/// ignored — the collection is <paramref name="From"/>, and this is a whole match set rather than a
/// page of one.
/// </param>
/// <param name="Copy">
/// Leave them in <paramref name="From"/> as well. A puzzle can be in any number of collections, so
/// this is not a second row or a second puzzle — it is the same puzzle in both places.
/// <para>
/// Forced on you by <paramref name="From"/> in one case: taking a puzzle <i>out</i> of a collection
/// an importer owns would be undone by the next import, so a move out of one is refused and copying
/// is the thing that can actually be done.
/// </para>
/// </param>
public record MovePuzzlesRequestDto(
    string From,
    IReadOnlyList<string>? PuzzleIds = null,
    PuzzleFilterDto? Matching = null,
    bool Copy = false);

/// <summary>
/// What a move did.
/// </summary>
/// <param name="Matched">How many puzzles the request picked out of the source collection.</param>
/// <param name="Added">
/// How many of those the target did not already hold. Lower than <paramref name="Matched"/> when
/// some were already in both places, which is not an error — it is what "already filed there" looks
/// like.
/// </param>
/// <param name="Removed">How many left the source. 0 for a copy.</param>
/// <param name="Copied">Whether they were left in the source as well.</param>
public record MovePuzzlesResultDto(int Matched, int Added, int Removed, bool Copied);

/// <summary>
/// What a bulk labelling did.
/// </summary>
/// <param name="Changed">How many puzzles were renamed. 0 is a normal answer, not a failure.</param>
/// <param name="First">The label the first of them got, or null when none were.</param>
/// <param name="Last">The label the last of them got, or null when none were.</param>
public record BulkLabelResultDto(int Changed, string? First, string? Last);

/// <summary>
/// Asking for a number of fresh puzzles of each of the wanted difficulties.
/// </summary>
/// <param name="Difficulty">
/// One difficulty, for a caller that only ever wants one. Folded in with
/// <paramref name="Difficulties"/> rather than competing with it.
/// </param>
/// <param name="Count">
/// How many to make <i>of each</i> wanted difficulty — or how many altogether when none is wanted.
/// Per difficulty rather than across them because the levels do not turn up equally often: a
/// hundred puzzles asked for as "beginner or expert" would be a hundred beginners. Stored as they
/// are found, so a run stopped part-way keeps what it had.
/// </param>
/// <param name="CollectionId">Where they go. The builder's own collection when omitted.</param>
/// <param name="Workers">
/// How many cores to use. Every one of them by default, and clamped to that — attempts are
/// independent, so this is the one thing in the application that scales with the machine.
/// </param>
/// <param name="Difficulties">
/// The words a rating would be labelled with — <c>beginner</c>…<c>expert</c>, or <c>machine</c> for
/// the ones no technique in the catalogue cracks — or empty for whatever the generator happens to
/// produce. Matched as labels rather than as levels, because that is what the person choosing them
/// is reading.
/// <para>
/// Asking for a level the shape cannot reach is not an error and cannot be detected as one: a run
/// that finds nothing looks exactly like a run that has not found anything <i>yet</i>. What it saw
/// instead is reported, and stopping it is the answer. That is worth knowing twice over here, since
/// one unreachable level among four keeps the whole run going.
/// </para>
/// </param>
public record GenerationRequestDto(
    string GeometryId,
    string? Difficulty = null,
    int Count = 1,
    string? CollectionId = null,
    int? Workers = null,
    IReadOnlyList<string>? Difficulties = null);
