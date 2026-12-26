using System.Diagnostics;

namespace SudokuLib.Api.Services;

/// <summary>
/// How hard the "nothing easier applies" claim is for one position. Ordered from strongest.
/// </summary>
public enum Minimality
{
    /// <summary>No technique with a lower score fires anywhere on the board.</summary>
    Minimal,

    /// <summary>Cheaper techniques fire elsewhere, but none makes any of these eliminations.</summary>
    Focused,

    /// <summary>A cheaper technique reaches these cells too. It is named on the example.</summary>
    Illustrative,
}

/// <summary>
/// What the miner found in one position, before it is turned into a DTO.
/// </summary>
public sealed record MinedExample(
    string Slug,
    string GeometryId,
    Minimality Minimality,
    IReadOnlyList<string> AlsoFires,
    PositionSnapshot Snapshot,
    PatternInstance Instance,
    ExampleSourceDto Source);

/// <summary>
/// Finds positions in the bundled corpora that demonstrate a technique, preferring ones where
/// nothing easier applies.
///
/// <para>
/// The search needs one solve per puzzle, not one per technique. <c>MetaStrategy</c> applies the
/// cheapest firing technique and then restarts from the easiest, so at every position the pipeline
/// visits, every technique cheaper than the one that fires has just been tried and failed. Each
/// visited position is therefore a strictly minimal example for whatever fired there — and one
/// instrumented solve produces them for all thirty-eight techniques at once.
/// </para>
/// <para>
/// Ten techniques will nonetheless yield nothing this way, and that is a fact about the catalogue
/// rather than about the search: a technique that is dominated by a cheaper one — the hidden
/// triple, the quadruples, the 2-string kite, the jellyfish, the X-chain, the double implication
/// chain — is never the cheapest thing that fires, anywhere. For those the miner falls back to a
/// weaker but still checkable claim (see <see cref="Minimality"/>), and where even that finds
/// nothing the example has to be built by hand.
/// </para>
/// <para>
/// Backtracking is deliberately excluded. Guessing is not a human technique and positions reached
/// past a guess are not teaching material.
/// </para>
/// </summary>
public class ExampleMiner(PuzzleService puzzles, PuzzleLibrary library, SolverPool solvers)
{
    #region Public properties and methods

    /// <summary>
    /// Walks a collection and returns every example it can find.
    /// </summary>
    /// <param name="collectionId">Collection to walk, or null for every available single-grid one.</param>
    /// <param name="limit">Maximum puzzles to walk per collection; -1 for all.</param>
    /// <param name="budget">Wall-clock budget per puzzle. The cross puzzles run from 300 ms to
    /// half a minute and the slowest are the ones nothing can crack, so a bound is not optional
    /// there.</param>
    /// <param name="branch">Also follow side trajectories: at a position where several techniques
    /// fire, continue with each of them rather than only the cheapest. The pipeline alone visits
    /// one path per puzzle, and a technique that a cheaper one always beats never gets a turn on
    /// it; branching reaches positions the pipeline does not. Costs a multiple of the run time.</param>
    /// <param name="cap">Stop recording a technique once it has this many candidates. Without a
    /// bound the branched pass finds two hundred thousand naked singles before it finds one
    /// jellyfish; with it, the common techniques fill up early and the search spends its time on
    /// the rare ones.</param>
    /// <param name="branchLimit">How many puzzles the default run's branched pass walks. It is
    /// the only source of the techniques a cheaper one always beats, so it is what decides how many
    /// different boards those get — twenty practice positions from three puzzles are three pictures
    /// seven times over.</param>
    /// <param name="progress">Called with the puzzle name as each one starts.</param>
    public IReadOnlyList<MinedExample> Mine(
        string? collectionId = null,
        int limit = -1,
        TimeSpan? budget = null,
        int branch = 0,
        int cap = DefaultCap,
        int branchLimit = DefaultBranchLimit,
        Action<string>? progress = null,
        CancellationToken cancellation = default)
    {
        var found = new List<MinedExample>();
        var counts = new Dictionary<string, int>();

        foreach (var pass in Passes(collectionId, limit, branch, branchLimit))
            found.AddRange(MineInParallel(pass, budget ?? DefaultBudget, cap, counts, progress,
                                          cancellation));

        return found;
    }

    /// <summary>
    /// One pass, one puzzle per core.
    ///
    /// <para>
    /// Branching costs half a minute a puzzle and is the only source of the techniques a cheaper
    /// one always beats, so that pass was the first worth spreading; the straight passes followed
    /// when they were made to walk the whole of top1465, which is where the rarest techniques have
    /// to be looked for. Each puzzle is mined against its own counts — bounded by <see
    /// cref="PerPuzzleCap"/> alone — and the results are merged afterwards in corpus order, which
    /// is where the per-technique cap is applied: the same puzzles fill it whichever core happened
    /// to finish first.
    /// </para>
    /// </summary>
    private IEnumerable<MinedExample> MineInParallel(
        Pass pass, TimeSpan budget, int cap, Dictionary<string, int> counts,
        Action<string>? progress, CancellationToken cancellation)
    {
        var puzzles = Puzzles(pass, cancellation).ToArray();
        var results = new IReadOnlyList<MinedExample>[puzzles.Length];

        Parallel.For(0, puzzles.Length,
            new ParallelOptions { CancellationToken = cancellation },
            index =>
            {
                var (collection, puzzleId, geometryId, values) = puzzles[index];
                progress?.Invoke($"{collection}/{puzzleId}");

                results[index] = MinePuzzle(collection, puzzleId, geometryId, values, budget,
                                            pass.Branch, int.MaxValue, [], cancellation);
            });

        var merged = new List<MinedExample>();
        foreach (var result in results)
        {
            // a puzzle's positions for one technique are kept or dropped together, the way the
            // sequential pass stops recording a technique once its cap is reached
            foreach (var group in result.GroupBy(m => m.Slug))
            {
                counts.TryGetValue(group.Key, out int already);
                if (already >= cap)
                    continue;

                merged.AddRange(group);
                counts[group.Key] = already + group.Count();
            }
        }

        return merged;
    }

    /// <summary>
    /// What a full run does when no collection is named.
    ///
    /// <para>
    /// One straight pipeline pass produces strictly minimal examples for most of the catalogue,
    /// and the harder corpus reaches four more. What is left over are the techniques a cheaper one
    /// always beats, and the only thing that reaches those is branching — which is expensive, so it
    /// runs over a handful of puzzles rather than the corpus.
    /// </para>
    /// <para>
    /// The straight pass walks the whole of top1465. It used to stop at four hundred, and the
    /// corpora walked that way held a BUG in twenty-one puzzles — short of the twenty-four
    /// different boards its examples and practice need.
    /// </para>
    /// </summary>
    private static IEnumerable<Pass> Passes(string? collectionId, int limit, int branch, int branchLimit)
    {
        if (collectionId is not null)
        {
            yield return new Pass(collectionId, limit, branch);
            yield break;
        }

        foreach (var set in new[] { "opensudoku-easy", "opensudoku-medium", "opensudoku-hard", "opensudoku-very-hard" })
            yield return new Pass(set, limit, branch);

        yield return new Pass(Top1465CollectionId, limit, branch);

        // the expensive pass, deliberately smaller than the corpus - and over unrelated puzzles,
        // because the front of top1465 is crowded with relatives: its first hundred puzzles are
        // seventy-one families, and two puzzles of one family tend to give boards that look alike,
        // of which the selector takes one
        if (branch == 0 && branchLimit > 0)
            yield return new Pass(Top1465CollectionId, branchLimit, 1, Unrelated: true);
    }

    /// <param name="Unrelated">Take <paramref name="Limit"/> puzzles no two of which are <see
    /// cref="Relatives"/>, rather than the first that many.</param>
    private record Pass(string Collection, int Limit, int Branch, bool Unrelated = false);

    /// <summary>
    /// Whether two puzzles are relatives: more than half the clues of one are clues of the other.
    ///
    /// <para>
    /// top1465 holds families of puzzles a clue or two apart. The line between them and the rest is
    /// wide: over its first three hundred puzzles, a pair shares at most three clues in ten or at
    /// least six, and nothing in between to speak of. Comparing clue strings cell by cell instead,
    /// the way <see cref="ExampleSelector.LookAlike"/> compares boards, does not draw it — a clue
    /// string is mostly blank, and two unrelated puzzles laid out on the same pattern of clues agree
    /// on every blank. That rule kept thirty-one of the first hundred puzzles; this one keeps
    /// seventy-one.
    /// </para>
    /// </summary>
    public static bool Relatives(string a, string b)
    {
        if (a.Length != b.Length)
            return false;

        int shared = 0, inA = 0, inB = 0;
        for (int i = 0; i < a.Length; i++)
        {
            bool clueA = a[i] != PuzzleMapper.BlankChar;
            bool clueB = b[i] != PuzzleMapper.BlankChar;

            if (clueA) inA++;
            if (clueB) inB++;
            if (clueA && a[i] == b[i]) shared++;
        }

        return shared * 2 > Math.Min(inA, inB);
    }

    /// <summary>
    /// The puzzles of one pass, as raw value strings. A collection that holds nothing — because it
    /// was never imported — yields nothing rather than throwing, which is the same tolerance the
    /// file-based library had for a corpus that was not checked out.
    /// <para>
    /// The top1465 corpus used to be a special case here, read straight off disk because the library
    /// could not offer it. Every corpus is a collection in the store now, so there is one path.
    /// </para>
    /// </summary>
    private IEnumerable<(string Collection, string PuzzleId, string GeometryId, string Values)> Puzzles(
        Pass pass, CancellationToken cancellation)
    {
        // An iterator cannot await, and mining is an offline tool rather than a request path, so the
        // corpus is fetched in one blocking call and then walked.
        var corpus = library.GetValuesAsync(pass.Collection, pass.Unrelated ? -1 : pass.Limit, cancellation)
                            .GetAwaiter().GetResult();

        var taken = new List<string>();
        foreach (var entry in corpus)
        {
            cancellation.ThrowIfCancellationRequested();

            if (pass.Unrelated)
            {
                if (taken.Count >= pass.Limit)
                    yield break;

                if (taken.Any(t => Relatives(t, entry.Values)))
                    continue;

                taken.Add(entry.Values);
            }

            yield return (pass.Collection, entry.Id, entry.GeometryId, entry.Values);
        }
    }

    /// <summary>
    /// Walks one puzzle from its clue state to wherever the human techniques stall, recording an
    /// example at every step.
    /// </summary>
    public IReadOnlyList<MinedExample> MinePuzzle(
        string collectionId, string puzzleId, string geometryId, string values,
        TimeSpan budget, int branch = 0, int cap = DefaultCap,
        Dictionary<string, int>? counts = null, CancellationToken cancellation = default)
    {
        counts ??= [];
        var found = new List<MinedExample>();
        var clock = Stopwatch.StartNew();

        // what this one puzzle has contributed so far, per technique
        var fromHere = new Dictionary<string, int>();

        var collector = new EvidenceCollector();
        var catalogue = StrategyFactory.Create().WithEvidence(collector);

        var sudoku = puzzles.Create(geometryId, values, puzzleId);
        Walk(sudoku, PositionSnapshot.Of(values), branch);

        return found;

        // one trajectory: apply the cheapest firing technique, record what it argued, repeat.
        // With `remainingBranches` left, also follow each *other* firing technique from the same
        // position - the only way to reach a position where a dominated technique gets a turn.
        void Walk(MultiSudoku puzzle, PositionSnapshot start, int remainingBranches)
        {
            Position.Restore(puzzle, start);

            for (int step = 0; clock.Elapsed < budget; step++)
            {
                cancellation.ThrowIfCancellationRequested();

                // the position as it stands is what the example will show, so it is captured
                // before anything is applied to it
                var snapshot = Position.Snapshot(puzzle);
                var firing = new List<ISolverStrategy>();

                collector.Clear();
                ISolverStrategy? fired = null;
                foreach (var strategy in catalogue)
                    if (puzzle.Apply(strategy).Count > 0)
                    {
                        fired = strategy;
                        break;
                    }

                if (fired is null)
                    return;

                Record(snapshot, fired, step);

                if (remainingBranches > 0)
                {
                    // which else could have gone here? asked on a clean copy each time, because
                    // applying one moves the position out from under the next
                    var side = puzzles.Create(geometryId, null, puzzleId);
                    foreach (var strategy in catalogue.Where(x => x != fired))
                    {
                        Position.Restore(side, snapshot);
                        collector.Clear();
                        if (side.Apply(strategy).Count > 0)
                        {
                            Record(snapshot, strategy, step);
                            firing.Add(strategy);
                        }
                    }

                    foreach (var alternative in firing)
                    {
                        Position.Restore(side, snapshot);
                        collector.Clear();
                        side.Apply(alternative);
                        Walk(side, Position.Snapshot(side), remainingBranches - 1);
                    }

                    // Walk left `puzzle` alone, but the branches shared `collector`; restore the
                    // trajectory this frame is following before carrying on
                    Position.Restore(puzzle, snapshot);
                    collector.Clear();
                    puzzle.Apply(fired);
                }
            }
        }

        void Record(PositionSnapshot snapshot, ISolverStrategy strategy, int step)
        {
            var info = TechniqueCatalogue.TryGet(strategy);
            if (info is null)
                return;

            counts.TryGetValue(info.Slug, out int already);
            if (already >= cap)
                return;

            // One puzzle is one picture however many times it is visited: a branched walk reaches
            // the same pattern from dozens of neighbouring positions, and without this the cap
            // fills from the first few puzzles and the rare techniques come out of three boards.
            fromHere.TryGetValue(info.Slug, out int mine);
            if (mine >= PerPuzzleCap)
                return;

            counts[info.Slug] = already + collector.Instances.Count;
            fromHere[info.Slug] = mine + collector.Instances.Count;

            foreach (var instance in collector.Instances)
                found.Add(new MinedExample(
                    Slug: info.Slug,
                    GeometryId: geometryId,
                    // provisional: Classify decides the real tier when the example is verified
                    Minimality: Minimality.Minimal,
                    AlsoFires: [],
                    Snapshot: snapshot,
                    Instance: instance,
                    Source: new ExampleSourceDto("mined", collectionId, puzzleId, step)));
        }
    }

    /// <summary>
    /// Checks an example's minimality claim against a freshly rebuilt position, and returns the
    /// strongest tier the position actually supports.
    /// <para>
    /// This is the same check the test suite runs. It lives here so the miner can label an example
    /// correctly in the first place rather than the test discovering it was optimistic.
    /// </para>
    /// </summary>
    public (Minimality Tier, IReadOnlyList<string> AlsoFires) Classify(
        string geometryId, PositionSnapshot snapshot, string slug,
        IReadOnlyList<CellSymbolGroup> eliminations)
    {
        var technique = StrategyFactory.Create().First(s => TechniqueCatalogue.SlugOf(s) == slug);
        var targets = eliminations
            .SelectMany(e => e.Symbols.Select(sym => (e.Cell.Id, sym.Value)))
            .ToHashSet();

        var cheaperThatFire = new List<string>();
        bool anyOverlaps = false;

        foreach (var cheaper in StrategyFactory.Create().Where(s => Score(s) < Score(technique)))
        {
            // each cheaper technique is tried on its own copy: applying one would move the
            // position out from under the next
            var probe = puzzles.Create(geometryId, null, "probe");
            Position.Restore(probe, snapshot);

            var updates = probe.Apply(cheaper);
            if (updates.Count == 0)
                continue;

            cheaperThatFire.Add(cheaper.Name);

            if (updates.Any(u => u.Symbols.Any(sym => targets.Contains((u.Cell.Id, sym.Value)))))
                anyOverlaps = true;
        }

        if (cheaperThatFire.Count == 0)
            return (Minimality.Minimal, []);

        return anyOverlaps
            ? (Minimality.Illustrative, cheaperThatFire)
            : (Minimality.Focused, cheaperThatFire);
    }

    /// <summary>
    /// Rebuilds a position and confirms it is still a proper puzzle with exactly one solution.
    /// <para>
    /// Worth doing for every mined example, not only the ones resting on uniqueness: a position
    /// with no solution at all would mean an earlier elimination was unsound, and that is worth
    /// finding out here rather than on a page.
    /// </para>
    /// </summary>
    public bool IsProper(string geometryId, PositionSnapshot snapshot)
    {
        var sudoku = puzzles.Create(geometryId, snapshot.Values, "check");

        using var lease = solvers.Rent(geometryId);
        return lease.Solver.Solve(sudoku, 2) == 1;
    }

    /// <summary>
    /// Every place a technique applies on a position, each with the pattern that justifies it.
    ///
    /// <para>
    /// A practice board has to accept whichever instance the player finds, not only the one the
    /// miner followed. Applying the technique once finds them all, but not all on the same board:
    /// most techniques report one pattern per pass and the base class goes round again, so every
    /// instance after the first was found on a board the earlier ones had already changed — and
    /// may only exist because of that. An instance is kept when nothing changed before it could
    /// have made it: no candidate at all changed in one of its own cells, and none of the symbols
    /// it argues about changed anywhere in the houses it names or its links run through. A value
    /// placed earlier counts as changing every candidate of its cell and its symbol throughout its
    /// houses, because that is what placing it does, without an elimination being recorded.
    /// </para>
    /// <para>
    /// The test is conservative on purpose: an instance wrongly dropped is a true find answered
    /// with "not this one", an instance wrongly kept is a pattern drawn over a board that does not
    /// show it.
    /// </para>
    /// </summary>
    public IReadOnlyList<PatternInstance> Firings(string geometryId, PositionSnapshot snapshot, string slug)
    {
        var collector = new EvidenceCollector();
        var technique = StrategyFactory.Create()
            .Where(s => TechniqueCatalogue.SlugOf(s) == slug)
            .WithEvidence(collector)
            .First();

        var sudoku = puzzles.Create(geometryId, null, "firings");
        Position.Restore(sudoku, snapshot);

        // Most techniques are built to stop after one pattern, because the solver restarts from the
        // cheapest after every hit; so the technique is applied again and again until it finds
        // nothing, the way the base class would if it were allowed to. Except where the argument
        // is not in the annotations: a contradiction chain propagates across the whole board, so
        // nothing below can tell whether an earlier elimination is what let a later one through,
        // and its first instance is the only one that is certainly about this board.
        int rounds = technique is Strategies.Expert.ContradictionChainStrategy ? 1 : MaxFiringRounds;
        for (int round = 0; round < rounds; round++)
            if (sudoku.Apply(technique).Count == 0 || sudoku.SolutionState == SolutionState.Solved)
                break;

        bool Shows(int cellId, char symbol)
            => snapshot.Values[cellId] == PuzzleMapper.BlankChar &&
               (snapshot.Candidates[cellId] == PositionSnapshot.AllCandidates ||
                snapshot.Candidates[cellId].Contains(symbol));

        var kept = new List<PatternInstance>();

        // what earlier instances changed: candidates by cell, and cells changed outright
        var changed = new HashSet<(int Cell, char Symbol)>();
        var filled = new HashSet<int>();

        foreach (var instance in collector.Instances)
        {
            bool concludes = instance.Eliminations.Count > 0 || instance.Placements.Count > 0;
            bool onThisBoard =
                instance.Eliminations.All(e => e.Symbols.All(sym => Shows(e.Cell.Id, sym.Value))) &&
                instance.Placements.All(p => Shows(p.Cell.Id, p.Symbol.Value)) &&
                instance.Candidates.All(n => Shows(n.Cell.Id, n.Symbol.Value));

            if (concludes && onThisBoard && !Disturbed(sudoku, instance, changed, filled))
                kept.Add(instance);

            // whether it was kept or not, what it changed is changed for everything after it
            foreach (var elimination in instance.Eliminations)
                foreach (var symbol in elimination.Symbols)
                    changed.Add((elimination.Cell.Id, symbol.Value));

            foreach (var placement in instance.Placements)
            {
                filled.Add(placement.Cell.Id);
                foreach (var partition in placement.Cell.Partitions)
                    foreach (var cell in partition)
                        changed.Add((cell.Id, placement.Symbol.Value));
            }
        }

        return kept;
    }

    /// <summary>
    /// Whether anything changed earlier could be what made an instance: any change to one of its
    /// own cells, or a change to one of its symbols in a house it names or one of its links runs
    /// through. An instance that names no symbol is disturbed by any change in those houses.
    /// </summary>
    private static bool Disturbed(
        MultiSudoku sudoku, PatternInstance instance,
        HashSet<(int Cell, char Symbol)> changed, HashSet<int> filled)
    {
        if (changed.Count == 0 && filled.Count == 0)
            return false;

        var own = new HashSet<int>();
        foreach (var note in instance.Cells) own.Add(note.Cell.Id);
        foreach (var note in instance.Candidates) own.Add(note.Cell.Id);
        foreach (var elimination in instance.Eliminations) own.Add(elimination.Cell.Id);
        foreach (var placement in instance.Placements) own.Add(placement.Cell.Id);

        if (own.Overlaps(filled) || changed.Any(c => own.Contains(c.Cell)))
            return true;

        var symbols = new HashSet<char>();
        foreach (var note in instance.Candidates) symbols.Add(note.Symbol.Value);
        foreach (var elimination in instance.Eliminations)
            foreach (var symbol in elimination.Symbols)
                symbols.Add(symbol.Value);
        foreach (var placement in instance.Placements) symbols.Add(placement.Symbol.Value);
        foreach (var link in instance.Links)
        {
            symbols.Add(link.From.Symbol.Value);
            symbols.Add(link.To.Symbol.Value);
        }

        var houses = new HashSet<int>();
        foreach (var note in instance.Partitions)
            foreach (var cell in note.Partition)
                houses.Add(cell.Id);

        // a strong link is a claim about the whole house the two ends share
        foreach (var link in instance.Links)
            foreach (var partition in sudoku.Partitions)
                if (partition.Contains(link.From.Cell) && partition.Contains(link.To.Cell))
                    foreach (var cell in partition)
                        houses.Add(cell.Id);

        return houses.Overlaps(filled) ||
               changed.Any(c => houses.Contains(c.Cell) && (symbols.Count == 0 || symbols.Contains(c.Symbol)));
    }

    /// <summary>
    /// The solution of a position, one character per cell, or null when it has none or several.
    /// </summary>
    public string? Solution(string geometryId, PositionSnapshot snapshot)
    {
        var sudoku = puzzles.Create(geometryId, snapshot.Values, "solution");

        using var lease = solvers.Rent(geometryId);
        if (lease.Solver.Solve(sudoku, 2) != 1)
            return null;

        return sudoku.AsString(PuzzleMapper.BlankChar);
    }

    /// <summary>
    /// The catalogue's ordering key: level first, then the technique's difficulty score. The same
    /// expression <see cref="StrategyFactory.Create"/> sorts by, so "cheaper" here means exactly
    /// what "applied earlier" means there.
    /// </summary>
    public static int Score(ISolverStrategy strategy) => (int)strategy.Level * 1_000_000 + strategy.Priority;

    /// <summary>
    /// Id the top1465 corpus is asked for by. It is an ordinary collection in the store now — it
    /// used to be read straight off disk, because the file-based library had no way to offer it.
    /// </summary>
    public const string Top1465CollectionId = "magictour-top1465";

    private static TimeSpan DefaultBudget => TimeSpan.FromSeconds(60);

    /// <summary>Candidates kept per technique before the search stops looking for more of it.</summary>
    public const int DefaultCap = 400;

    /// <summary>
    /// Candidates any one puzzle may contribute to a technique. Enough to leave the selector a
    /// choice of positions within a puzzle, few enough that the cap is spread over many — and
    /// the selector takes at most one board from a puzzle, so it is the number of puzzles under
    /// the cap that decides how many different boards a technique can have. At twelve the cap
    /// filled from thirty-odd puzzles and the rest of the walk was thrown away.
    /// </summary>
    public const int PerPuzzleCap = 4;

    /// <summary>
    /// How many times <see cref="Firings"/> re-applies a technique looking for further instances.
    /// A bound rather than "until it stops", because the singles would otherwise solve the board.
    /// </summary>
    private const int MaxFiringRounds = 12;

    /// <summary>
    /// Puzzles the default run branches over. A hundred and fifty, because unique rectangle type 5
    /// is all but always beaten by type 2 on the same cells and so comes almost entirely from
    /// branching: a hundred puzzles left it with sixteen to eighteen different boards of the
    /// twenty-four its examples and practice need, and a hundred and fifty unrelated ones give it
    /// exactly twenty-four. That is no margin at all, so this is the first number to raise if a
    /// change to the catalogue leaves it short.
    /// </summary>
    public const int DefaultBranchLimit = 150;

    #endregion
}
