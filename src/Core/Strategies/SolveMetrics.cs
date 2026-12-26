namespace SudokuLib.Strategies;

/// <summary>
/// What one solve cost, in numbers that can be compared between puzzles.
/// <para>
/// The engine used to reduce a solve to one thing: the hardest technique level it needed. That is a
/// five-valued enum over a catalogue of thirty-nine scored techniques, and it throws away almost
/// everything the solve knew. Measured against the four bundled OpenSudoku collections it ranks
/// their own easy-to-very-hard ordering at a Spearman correlation of 0.58, and it calls 72 of the
/// hundred "hard" puzzles and 32 of the hundred "very hard" ones exactly what it calls all hundred
/// "easy" ones — <c>beginner</c>. Those puzzles really do need only beginner techniques. They are
/// not equally easy, and nothing in the old rating could say so.
/// </para>
/// <para>
/// Re-banding the catalogue against what a markless player can actually see — see
/// <c>TestStrategyCatalogue.Bands</c> — lifted that 0.58 to 0.674 on its own, which is what the
/// effort rule below used to be worth. The numbers quoted throughout this file were measured
/// before that and are kept as the record of why each metric is here; see
/// <see cref="BeginnerCeiling"/> for what changed.
/// </para>
/// <para>
/// Everything here except the option counts is read off a path the solver already walked, so the
/// measurement is free. See <see cref="SolveStep.Options"/> for the part that is not.
/// </para>
/// </summary>
public sealed record SolveMetrics
{
    #region Constants

    /// <summary>
    /// How many of a solve's opening deductions <see cref="MeanOptions"/> averages over.
    /// <para>
    /// Averaging over the whole solve is measurably worse — the same corpus ranks at 0.45 rather
    /// than 0.64 — because the tail of a Sudoku is easy whatever the puzzle: once enough cells are
    /// filled, singles cascade and every puzzle looks alike. The opening is where a puzzle is
    /// difficult, and where a solver decides whether it is worth their evening. Twenty to thirty
    /// steps is where Pelánek's evaluation of the same metric puts the optimum.
    /// </para>
    /// </summary>
    public const int OptionWindow = 20;

    /// <summary>
    /// Highest <see cref="Effort"/> still called <c>beginner</c>: the dearest technique in the
    /// beginner band, which is the hidden single at 14.
    /// <para>
    /// <b>Each ceiling is the top of its band's scores, and that is not a coincidence.</b> A band
    /// is a claim about what the puzzle demands of a solver — the beginner band is what can be
    /// solved with no pencil marks at all — and effort is the mean cost of a move. Setting the
    /// ceiling at the band's dearest technique makes the rule read "your average move cost more
    /// than anything in this band charges, so you were not solving in this band", which cannot
    /// contradict the band it sits on. At any lower value it can, and did: at 7 a solve of nothing
    /// but hidden singles averaged 14 and was called intermediate, although a player needed no
    /// marks for a single move of it.
    /// </para>
    /// <para>
    /// The practical consequence is that promotion by effort almost never fires now. Measured over
    /// the four bundled OpenSudoku collections, <see cref="Level"/> ranks their own ordering at
    /// 0.674 and <see cref="MaxLevel"/> alone at 0.674 — the same number to three places. A grid
    /// search over every pair of the two ceilings above finds 0.679 at best. The re-banding of the
    /// catalogue absorbed the work this rule was doing: it was worth 0.09 when the beginner band
    /// ran to a score of 70, and it is worth 0.005 now. It is kept because it costs nothing and
    /// still catches a pathological solve, not because it is carrying the rating.
    /// </para>
    /// </summary>
    public const double BeginnerCeiling = 14;

    /// <summary>
    /// Highest <see cref="Effort"/> still called <c>intermediate</c>: the hidden triple at 100, the
    /// dearest technique in that band. See <see cref="BeginnerCeiling"/> for why it is that and not
    /// a tuned value.
    /// </summary>
    public const double IntermediateCeiling = 100;

    /// <summary>
    /// Highest <see cref="Effort"/> still called <c>advanced</c>: the WXYZ-wing at 210, the dearest
    /// technique in that band.
    /// </summary>
    public const double AdvancedCeiling = 210;

    #endregion
    #region Public properties and methods

    /// <summary>Hardest technique level the solve needed. What the rating used to be, on its own.</summary>
    public required SolverStrategyLevel MaxLevel { get; init; }

    /// <summary>
    /// Score of the hardest technique the solve needed, on the catalogue's 4–500 scale: 4 for a
    /// full house, 5 for a cross-hatch, 500 for a contradiction chain. Ranks the bundled corpora at
    /// 0.80. A rating whose <c>MaxScore</c> is 5 or less needed nothing but full houses and
    /// cross-hatching, which is the gentlest thing a puzzle can be.
    /// </summary>
    public required int MaxScore { get; init; }

    /// <summary>
    /// The scores of every deduction added up — how much work the whole solve was, not just how
    /// hard its worst moment was. Ranks the bundled corpora at 0.83, and it costs nothing. It used
    /// to be the strongest single predictor; since the re-banding <see cref="Effort"/> is, at 0.84,
    /// and effort is size-independent where this is not.
    /// </summary>
    public required int TotalScore { get; init; }

    /// <summary>
    /// Deductions in the solve. Not <c>Rating.StepCount</c>, which counts changed cells.
    /// </summary>
    public required int DeductionCount { get; init; }

    /// <summary>
    /// How many different techniques the solve called on. A puzzle that needs eight of them feels
    /// harder than one that needs two at the same peak, and it ranks the corpora at 0.81.
    /// </summary>
    public required int TechniqueCount { get; init; }

    /// <summary>
    /// The longest run of consecutive deductions that placed no value — the stretch where a solver
    /// is only clearing pencil marks and the grid appears not to move.
    /// </summary>
    public required int LongestEliminationRun { get; init; }

    /// <summary>
    /// Score of the technique the solve opened with. Sudoku Explainer calls the same idea the
    /// diamond rating: how hard it is to get started at all.
    /// </summary>
    public required int FirstMoveScore { get; init; }

    /// <summary>
    /// Hardest technique needed to reach the first placed value, or 0 if the solve never placed one.
    /// Sudoku Explainer's pearl rating. Together with <see cref="MaxScore"/> it separates a puzzle
    /// that opens brutally and then relents from one that is gentle until a single hard step.
    /// </summary>
    public required int FirstPlacementScore { get; init; }

    /// <summary>
    /// How many cells the solve left empty. 0 when it finished.
    /// <para>
    /// The measure to order unfinished solves by, and the reason <see cref="TotalScore"/> is not:
    /// the total is the sum over the deductions that happened, so on a solve that stopped it says
    /// how far the catalogue got rather than how hard the puzzle is — and says it backwards. A
    /// puzzle abandoned two cells from the end totals more than one abandoned on the first move.
    /// </para>
    /// </summary>
    public required int CellsLeft { get; init; }

    /// <summary>
    /// Mean number of deductions available per position over the first <see cref="OptionWindow"/>
    /// steps, or null when nothing measured it.
    /// <para>
    /// Ten ways to make the next move is easier than one way of the same difficulty, and this is
    /// that. Pelánek evaluates the same quantity against thousands of hours of human solving and
    /// gets 0.67–0.69, close to what the hardest-technique metric manages there.
    /// <para>
    /// <b>It ranked the bundled corpora at −0.64 before the catalogue was re-banded and ranks them
    /// at −0.07 now, which is to say it has stopped working.</b> The count is taken against the
    /// band the solve is in — <see cref="MetaStrategy"/> offers a position only to the techniques
    /// in the band that fired — and the beginner band lost the naked single, which was most of what
    /// a beginner position had to offer. <see cref="MinOptions"/> and
    /// <see cref="ForcedStepCount"/> ask how narrow the tightest position was rather than how wide
    /// the average one is, and they went the other way: −0.37 to −0.70, and 0.43 to 0.74. Do not
    /// read this one as a difficulty until it has been re-established against the current bands.
    /// </para>
    /// </para>
    /// </summary>
    public double? MeanOptions { get; init; }

    /// <summary>Fewest deductions any one position offered, or null when nothing measured it.</summary>
    public int? MinOptions { get; init; }

    /// <summary>
    /// How many positions offered exactly one way forward, or null when nothing measured it.
    /// <para>
    /// <b>Read it against the band it was counted in.</b> <see cref="MetaStrategy"/> offers a
    /// position only to the techniques in the same level band as the one that fired, so a puzzle
    /// solved inside a narrow band is counted as forced far more often than one solved inside a
    /// wide one — and the bands are not the same width. This used to be zero for every one of the
    /// bundled easy puzzles, when a beginner was assumed to see locked candidates and the pairs as
    /// well as the singles; with the band narrowed to the three singles it no longer is, because
    /// there is only one kind of move left to be down to. Nothing was lost by that, because nothing
    /// scores this — see <see cref="MeanOptions"/> for why the option counts are worth storing and
    /// not worth paying for — but a comparison across two puzzles solved in different bands is not
    /// one this number can settle.
    /// </para>
    /// </summary>
    public int? ForcedStepCount { get; init; }

    /// <summary>
    /// The average difficulty score of a deduction in this solve.
    /// <para>
    /// <see cref="TotalScore"/> ranks slightly better but grows with the board: a 5-cross totals
    /// 2 200–7 500 where a 9×9 totals 125–3 900, so a threshold on it would call every cross puzzle
    /// expert. Dividing by the deductions removes the size and keeps all of the signal and then
    /// some: 0.84 against the corpora, the best of any single metric here, and the same range on
    /// both geometries. It is the one number worth putting in front of a player beside the label,
    /// which is what the app does.
    /// </para>
    /// </summary>
    public double Effort => DeductionCount == 0 ? 0 : (double)TotalScore / DeductionCount;

    /// <summary>
    /// The level this solve's <see cref="Effort"/> alone would put it at.
    /// </summary>
    public SolverStrategyLevel EffortLevel => Effort switch
    {
        0 => SolverStrategyLevel.Undefined,
        <= BeginnerCeiling => SolverStrategyLevel.Beginner,
        <= IntermediateCeiling => SolverStrategyLevel.Intermediate,
        <= AdvancedCeiling => SolverStrategyLevel.Advanced,
        _ => SolverStrategyLevel.Expert,
    };

    /// <summary>
    /// The level to call this puzzle: the harder of what its techniques demand and what its effort
    /// demands.
    /// <para>
    /// Taking the harder of the two rather than replacing one with the other is deliberate. A
    /// puzzle of two hundred trivial steps and one ALS-XZ has a low <see cref="Effort"/> and cannot
    /// be solved without an expert technique, so effort alone would lie about it; the old rating
    /// never lied, it was only silent. So this can raise a level and never lower one — every label
    /// stays true, and the long grinds stop hiding among the genuinely easy puzzles. On the bundled
    /// corpora it ranks their ordering at 0.674 — and so does <see cref="MaxLevel"/> alone, since
    /// the re-banding. All one hundred easy puzzles are <c>beginner</c>, and none of them needs a
    /// pencil mark.
    /// </para>
    /// </summary>
    public SolverStrategyLevel Level => (SolverStrategyLevel)Math.Max((int)MaxLevel, (int)EffortLevel);

    /// <summary>
    /// Reads the numbers off a solve that has already happened.
    /// </summary>
    public static SolveMetrics From(MetaStrategy strategy)
    {
        var steps = strategy.Steps;

        if (steps.Count == 0)
            return Empty(strategy.MaxStrategyLevel, strategy.CellsLeft);

        int longestRun = 0, run = 0;
        foreach (var step in steps)
        {
            run = step.Places ? 0 : run + 1;
            if (run > longestRun)
                longestRun = run;
        }

        int firstPlacementScore = 0;
        foreach (var step in steps)
        {
            firstPlacementScore = Math.Max(firstPlacementScore, step.Strategy.Priority);
            if (step.Places)
                break;
        }

        var window = steps.Take(OptionWindow).ToArray();

        return new SolveMetrics
        {
            MaxLevel = strategy.MaxStrategyLevel,
            CellsLeft = strategy.CellsLeft,
            MaxScore = steps.Max(s => s.Strategy.Priority),
            TotalScore = steps.Sum(s => s.Strategy.Priority),
            DeductionCount = steps.Count,
            TechniqueCount = steps.Select(s => s.Strategy.Name).Distinct(StringComparer.Ordinal).Count(),
            LongestEliminationRun = longestRun,
            FirstMoveScore = steps[0].Strategy.Priority,

            // a solve that placed nothing has no first placement to have been hard to reach
            FirstPlacementScore = steps.Any(s => s.Places) ? firstPlacementScore : 0,

            MeanOptions = strategy.MeasuresOptions ? window.Average(s => (double)s.Options) : null,
            MinOptions = strategy.MeasuresOptions ? steps.Min(s => s.Options) : null,
            ForcedStepCount = strategy.MeasuresOptions ? steps.Count(s => s.Options == 1) : null,
        };
    }

    /// <summary>
    /// The measurement of a solve that made no deductions at all.
    /// </summary>
    public static SolveMetrics Empty(SolverStrategyLevel maxLevel = SolverStrategyLevel.Undefined,
                                     int cellsLeft = 0) => new()
    {
        MaxLevel = maxLevel,
        CellsLeft = cellsLeft,
        MaxScore = 0,
        TotalScore = 0,
        DeductionCount = 0,
        TechniqueCount = 0,
        LongestEliminationRun = 0,
        FirstMoveScore = 0,
        FirstPlacementScore = 0,
    };

    #endregion
}
