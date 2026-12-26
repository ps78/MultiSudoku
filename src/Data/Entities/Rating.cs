namespace SudokuLib.Data.Entities;

/// <summary>
/// What one version of the engine made of one puzzle.
/// <para>
/// Difficulty is not a property of a puzzle; it is a measurement, and it is only meaningful next to
/// the technique catalogue that produced it. Re-rating a technique changes what every stored rating
/// means — which is exactly how 13 of the 18 difficulty labels baked into the old file names went
/// wrong. Keying a rating by <see cref="CatalogueHash"/> makes a stale rating a query rather than a
/// discovery: the current rating is the row whose hash matches the catalogue in the running build,
/// and anything else is visibly out of date instead of quietly wrong.
/// </para>
/// <para>
/// The same argument applies to how the numbers are derived from a solve, which is what
/// <see cref="MetricsVersion"/> is for. See <see cref="SolveMetrics"/> for what each of them means
/// and how well it actually predicts difficulty.
/// </para>
/// </summary>
public class Rating
{
    /// <summary>
    /// How this row's numbers were derived from a solve. A rating produced by an older definition
    /// is stale in the same way as one produced by an older catalogue, and
    /// <see cref="IPuzzleRepository.NeedingRatingAsync"/> hands both back as work.
    /// <para>
    /// Bump this whenever a stored column changes meaning: a new metric, a different formula, or a
    /// moved threshold in <see cref="SolveMetrics"/>. Version 1 was max technique level and a
    /// backtrack count; version 2 added the score, effort and option metrics; version 3 moved the
    /// effort ceilings onto the band maxima, when the catalogue was re-banded around what a player
    /// without pencil marks can see.
    /// </para>
    /// <para>
    /// That re-banding changes <c>CatalogueHash</c>, which would have marked every stored rating
    /// stale by itself. This is bumped as well because the two say different things — the hash says
    /// the techniques changed, this says the arithmetic over them did — and a reader of an old row
    /// should not have to work out which.
    /// </para>
    /// </summary>
    public const int CurrentMetricsVersion = 3;

    public int Id { get; set; }

    public int PuzzleId { get; set; }

    public Puzzle? Puzzle { get; set; }

    /// <summary>Assembly version of the engine that produced this rating.</summary>
    public required string EngineVersion { get; set; }

    /// <summary>
    /// Hash of the technique catalogue's classification at rating time — the value
    /// <c>TechniqueMapper.CatalogueHash()</c> returns. A rating whose hash differs from the running
    /// build's is stale.
    /// </summary>
    public required string CatalogueHash { get; set; }

    /// <summary>Which definition of the metrics below produced them.</summary>
    public int MetricsVersion { get; set; } = CurrentMetricsVersion;

    /// <summary>Whether the human solver finished the puzzle without guessing its way out.</summary>
    public bool Solved { get; set; }

    /// <summary>
    /// What to call this puzzle: the harder of the level its techniques demand and the level its
    /// effort demands. Stored rather than derived because it is what the difficulty filter runs
    /// against, and a filter that had to recompute a threshold per row could not use an index.
    /// </summary>
    public SolverStrategyLevel Level { get; set; }

    /// <summary>Hardest technique level the solve required.</summary>
    public SolverStrategyLevel MaxLevel { get; set; }

    /// <summary>
    /// Score of the hardest technique the solve required, on the catalogue's 4–500 scale. A value
    /// of 5 or less means the puzzle needed nothing but full houses and cross-hatching — the
    /// gentlest tier there is, answered here rather than by a band of its own.
    /// </summary>
    public int MaxScore { get; set; }

    /// <summary>Every deduction's score added up — the whole cost of the solve.</summary>
    public int TotalScore { get; set; }

    /// <summary>Deductions in the solve. <see cref="StepCount"/> counts changed cells instead.</summary>
    public int DeductionCount { get; set; }

    /// <summary>How many different techniques the solve needed.</summary>
    public int TechniqueCount { get; set; }

    /// <summary>Longest run of consecutive deductions that placed nothing.</summary>
    public int LongestEliminationRun { get; set; }

    /// <summary>Score of the technique the solve opened with.</summary>
    public int FirstMoveScore { get; set; }

    /// <summary>Hardest technique needed to reach the first placed value, or 0 if none was placed.</summary>
    public int FirstPlacementScore { get; set; }

    /// <summary>
    /// Mean number of ways forward over the solve's opening, or null when the run did not measure
    /// it. Measuring roughly doubles the cost of a solve, so it is opt-in and most rows have none.
    /// </summary>
    public double? MeanOptions { get; set; }

    /// <summary>Fewest ways forward any one position offered, or null when unmeasured.</summary>
    public int? MinOptions { get; set; }

    /// <summary>Positions that offered exactly one way forward, or null when unmeasured.</summary>
    public int? ForcedStepCount { get; set; }

    /// <summary>
    /// How many cells the solve left empty — 0 when it finished, and null for a rating written
    /// before this was recorded.
    /// <para>
    /// The measure to order unfinished solves by. <see cref="TotalScore"/> cannot do it: on a solve
    /// that stopped, the total is the sum over the deductions it managed, so it says how far the
    /// catalogue got rather than how hard the puzzle is — and says it backwards. Nullable rather
    /// than a metrics-version bump, so that every rating already in the store stays current and the
    /// three million puzzles do not need measuring again to gain a column they can live without.
    /// </para>
    /// </summary>
    public int? CellsLeft { get; set; }

    /// <summary>How often the solver had to guess.</summary>
    public int BacktrackCount { get; set; }

    /// <summary>Number of changed cells in the solve path.</summary>
    public int StepCount { get; set; }

    /// <summary>
    /// How many cells each technique changed — one entry of <c>MetaStrategy.Path</c> per cell, which
    /// is what this has always been built from despite its name. See <see cref="StrategyApplications"/>
    /// for how often each was applied.
    /// </summary>
    public Dictionary<string, int> StrategyCounts { get; set; } = [];

    /// <summary>
    /// How often each technique was applied, as <c>MetaStrategy.CountApplications</c> counts it —
    /// or null for a rating measured before this was kept.
    /// <para>
    /// Kept beside <see cref="StrategyCounts"/> rather than replacing it because the two answer
    /// different questions: an ALS-XZ that clears five candidates is applied once and changes five
    /// cells. Nullable, and so no <see cref="CurrentMetricsVersion"/> bump: a rating without it is
    /// still a true rating, and a client that wants the figure works it out itself.
    /// </para>
    /// </summary>
    public Dictionary<string, int>? StrategyApplications { get; set; }

    /// <summary>
    /// Which techniques this solve used, as one bit per technique in <see cref="TechniqueBits"/>
    /// order — or null when the question does not arise.
    ///
    /// <para>
    /// The same fact as <see cref="StrategyCounts"/> without the counts, kept beside it because the
    /// counts cannot be asked a question. They are a JSON document keyed by display name, which is
    /// the right shape for showing a player what a puzzle needed and the wrong shape entirely for
    /// "find me a puzzle that needs an X-Wing and nothing harder" — no index reaches inside it. As
    /// a mask that question is two integer tests, and teaching mode is built on it.
    /// </para>
    /// <para>
    /// Null in three cases, all of which mean the same thing: do not offer this puzzle as an
    /// example of anything. A solve that did not finish records what the solver managed before it
    /// gave up, and "these techniques were enough" is the one claim it cannot make. A rating
    /// written before the counts were kept has nothing to convert. And a rating naming a technique
    /// this build no longer has cannot be mapped without guessing which one it meant — a mask that
    /// quietly dropped it would claim the puzzle needs less than it does, which is the one
    /// direction this must never fail in.
    /// </para>
    /// </summary>
    public long? TechniqueMask { get; set; }

    /// <summary>Wall-clock time the rating took. A 5-cross can be tens of seconds.</summary>
    public double ElapsedMs { get; set; }

    public DateTimeOffset RatedAt { get; set; }

    /// <summary>
    /// The average difficulty score of a deduction in this solve — the size-independent half of
    /// what <see cref="Level"/> is made of.
    /// </summary>
    public double Effort => DeductionCount == 0 ? 0 : (double)TotalScore / DeductionCount;

    /// <summary>
    /// The label the old file names carried — <c>expert+</c>, <c>intermediate</c>, <c>machine</c> —
    /// now derived on read rather than stored. Nothing can make it disagree with the numbers beside
    /// it, which is the whole point of computing it here.
    /// </summary>
    /// <remarks>
    /// Falls back to <see cref="MaxLevel"/> for a row written before <see cref="Level"/> existed, so
    /// a stale rating still reads as the word it was stored under rather than as "undefined".
    /// </remarks>
    public string Label => Solved
        ? (Level == SolverStrategyLevel.Undefined ? MaxLevel : Level).ToString().ToLowerInvariant() +
          (BacktrackCount > 0 ? "+" : "")
        : "machine";

    /// <summary>
    /// The <see cref="TechniqueMask"/> a rating's recorded counts support, or null when they
    /// support none. The three null cases are set out on the property.
    /// </summary>
    /// <remarks>
    /// Here rather than at each place a <see cref="Rating"/> is built, so that the rule is written
    /// once and the mask cannot disagree with the counts it was derived from.
    /// </remarks>
    public static long? MaskOf(Rating rating)
        => rating.Solved && rating.StrategyCounts.Count > 0
            ? SudokuLib.Strategies.Explain.TechniqueBits.MaskOfNames(rating.StrategyCounts.Keys)
            : null;

    public override string ToString() => $"{Label} ({CatalogueHash[..Math.Min(8, CatalogueHash.Length)]})";
}
