namespace SudokuLib.Api.Services;

/// <summary>
/// A human solve that has already happened, kept whole rather than reduced to numbers.
/// </summary>
/// <param name="Strategy">The solver that did the work. It carries the path the metrics come from.</param>
/// <param name="State">The solution state of the puzzle the strategy was applied to.</param>
/// <param name="ElapsedMs">Wall-clock time the solve took.</param>
public record Measurement(HumanStrategy Strategy, SolutionState State, double ElapsedMs);

/// <summary>
/// The last few human solves this process ran, by the clues they were run against.
/// <para>
/// The builder measures a puzzle before it is stored — <b>Check</b> counts the solutions and rates
/// what turns out to be proper — and until this existed that measurement was thrown away the moment
/// the puzzle was saved, because a draft had no identity to attach a rating to. Re-running the solve
/// on save would be the obvious fix and is the wrong one: a 5-cross costs up to half a minute, and
/// the answer is already known.
/// </para>
/// <para>
/// Identity is the content everywhere else in the store, so it is the key here too: a solve of a
/// value string is a solve of whichever puzzle that string turns out to be. The strategy is kept
/// rather than a <c>Rating</c> so that <c>PuzzleAnalyser.ToRating</c> stays the only way a solve
/// becomes a stored difficulty — two ways of deriving one could disagree, and a difficulty that
/// depended on which command produced it is the thing the store exists to rule out.
/// </para>
/// <para>
/// In memory and process-wide, like <see cref="AnalysisJobQueue"/>, and bounded for the same
/// reason: a session that measures all afternoon must not grow without end. Losing an entry costs
/// nothing but a re-measurement.
/// </para>
/// </summary>
public class RatingMemo
{
    #region Fields

    /// <summary>
    /// How many solves to remember. A person saves the puzzle they just measured, not the twentieth
    /// one back, so this only has to outlive the trip from <b>Check</b> to <b>Save</b>.
    /// </summary>
    public const int Capacity = 16;

    private readonly Dictionary<string, Measurement> _byClues = [];

    /// <summary>Insertion order, so the oldest entry is the one evicted.</summary>
    private readonly Queue<string> _order = new();

    private readonly object _gate = new();

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Records what a solve found. A second solve of the same clues replaces the first.
    /// </summary>
    /// <param name="geometryId">Geometry the clues were read against.</param>
    /// <param name="clues">The value string, as the core writes it.</param>
    public void Remember(string geometryId, string clues, Measurement measurement)
    {
        string key = Key(geometryId, clues);

        lock (_gate)
        {
            if (!_byClues.ContainsKey(key))
                _order.Enqueue(key);

            _byClues[key] = measurement;

            while (_order.Count > Capacity)
                _byClues.Remove(_order.Dequeue());
        }
    }

    /// <summary>
    /// What was measured of these clues, or null when nothing was — or when it has been evicted,
    /// which callers must treat the same way.
    /// </summary>
    public Measurement? Recall(string geometryId, string clues)
    {
        lock (_gate)
            return _byClues.GetValueOrDefault(Key(geometryId, clues));
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The geometry is part of the key because a value string alone is not a puzzle: the same 36
    /// characters are a different puzzle read as a 6x6 than as a fragment of something else.
    /// </summary>
    private static string Key(string geometryId, string clues) => $"{geometryId}:{clues}";

    #endregion
}
