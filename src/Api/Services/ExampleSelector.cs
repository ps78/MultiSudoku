using System.Security.Cryptography;
using System.Text;

namespace SudokuLib.Api.Services;

/// <summary>
/// Chooses which of the mined positions actually ship, and turns them into the example file and
/// the practice boards.
///
/// <para>
/// The miner finds far more positions than are useful — a single corpus produces thousands of
/// naked singles. Shipping the first few would show the same picture over and over, so the
/// selection is explicitly about spread: a different symbol, a row-shaped instance and a
/// column-shaped one, a small clean elimination next to one with more reach, a different puzzle.
/// </para>
/// </summary>
public class ExampleSelector(ExampleMiner miner)
{
    #region Public properties and methods

    /// <summary>
    /// Verifies every candidate and picks a spread of them per technique: the worked examples for
    /// the technique pages, and — from the same spread but never the same positions — the boards
    /// a player practises on.
    /// </summary>
    /// <param name="perTechnique">How many worked examples to keep. The harder techniques are worth
    /// more of them, so this is a floor that <see cref="Bonus"/> adds to.</param>
    /// <param name="practicePerTechnique">How many practice boards to keep on top. They come from
    /// the same pick as the examples and after them, so the page gets the strongest positions and
    /// a player never practises on a board the page has already solved in front of them.</param>
    /// <param name="maxVerified">How many candidates per technique may be verified at most. Null
    /// scales it with how many are wanted.</param>
    public MinedSelection Build(
        IEnumerable<MinedExample> candidates, int perTechnique = 2, int practicePerTechnique = 0,
        int? maxVerified = null, Action<string>? progress = null,
        CancellationToken cancellation = default)
    {
        // sorted before anything else looks at them, so that the same mining run selects the same
        // positions whatever order the corpus happened to be walked in
        var bySlug = candidates
            .DistinctBy(Fingerprint)
            .OrderBy(Fingerprint, StringComparer.Ordinal)
            .GroupBy(c => c.Slug)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var techniques = new List<TechniqueExamplesDto>();
        var practice = new List<TechniquePracticeFileDto>();

        string generated = DateTime.UtcNow.ToString("O");
        string hash = TechniqueMapper.CatalogueHash();

        foreach (var strategy in StrategyFactory.Create())
        {
            cancellation.ThrowIfCancellationRequested();

            string slug = TechniqueCatalogue.SlugOf(strategy);
            progress?.Invoke(slug);

            if (!bySlug.TryGetValue(slug, out var found))
            {
                techniques.Add(new TechniqueExamplesDto(slug, []));
                practice.Add(new TechniquePracticeFileDto(PracticeVersion, generated, hash, slug, []));
                continue;
            }

            int examples = perTechnique + Bonus(strategy);
            int wanted = examples + practicePerTechnique;
            var chosen = Choose(found, wanted, maxVerified ?? Math.Max(MaxVerified, wanted * 6),
                                cancellation);

            techniques.Add(new TechniqueExamplesDto(slug,
                [.. chosen.Take(examples).Select((example, index) => ToDto(example, $"{slug}-{index + 1}"))]));

            practice.Add(new TechniquePracticeFileDto(PracticeVersion, generated, hash, slug,
                [.. chosen.Skip(examples).Select(ToPractice).OfType<PracticePositionDto>()]));
        }

        return new MinedSelection(
            new TechniqueExampleFileDto(
                Version: 1,
                GeneratedUtc: generated,
                CatalogueHash: hash,
                Techniques: techniques),
            practice);
    }

    /// <summary>
    /// Turns one mined position into an example.
    /// </summary>
    public static TechniqueExampleDto ToDto(MinedExample example, string id) => new(
        Id: id,
        GeometryId: example.GeometryId,
        Minimality: example.Minimality.ToString(),
        AlsoFires: example.AlsoFires,
        Values: example.Snapshot.Values,
        Cells: TechniqueMapper.ToCellDtos(example.Snapshot),
        Annotations: TechniqueMapper.ToDto(example.Instance),
        Eliminations: TechniqueMapper.ToChanges(example.Instance.Eliminations),
        Placements: TechniqueMapper.ToChanges(example.Instance.Placements),
        Source: example.Source,
        Note: example.Instance.Note);

    /// <summary>
    /// How many extra examples a technique earns beyond the floor. The harder the argument, the
    /// less one picture is worth: a full house needs one, an ALS-XZ wants to be seen more than once
    /// before it makes sense.
    /// </summary>
    public static int Bonus(ISolverStrategy strategy) => strategy.Level switch
    {
        SolverStrategyLevel.Beginner => 0,
        SolverStrategyLevel.Intermediate => 1,
        _ => 2,
    };

    /// <summary>The version the practice files are written as.</summary>
    public const int PracticeVersion = 1;

    /// <summary>How many practice boards a technique is given by default.</summary>
    public const int PracticePerTechnique = 20;

    /// <summary>
    /// Whether two boards would read as the same picture: their digits agree in all but a few
    /// cells.
    ///
    /// <para>
    /// Different puzzles are not enough to make different boards. The top1465 corpus holds families
    /// of puzzles a clue or two apart, and two of them solved a little way in can come to the very
    /// same position, or to one that differs in a handful of cells and shows the same pattern in
    /// the same place. Measured over the boards that used to ship, fewer than one pair of unrelated
    /// puzzles in a thousand came closer than a third of the board, and most pairs of related ones
    /// did; those that did not had drifted far enough apart to be different pictures anyway. So the
    /// line is drawn there: two boards must disagree in at least one cell in three.
    /// </para>
    /// </summary>
    public static bool LookAlike(string a, string b)
    {
        if (a.Length != b.Length)
            return false;

        int differ = 0;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                differ++;

        return differ < a.Length / 3;
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Turns one verified position into a practice board: every place the technique applies there,
    /// and the solution moves are judged against. Null when either cannot be had, which for a
    /// verified position should not happen.
    /// </summary>
    private PracticePositionDto? ToPractice(MinedExample example)
    {
        var firings = miner.Firings(example.GeometryId, example.Snapshot, example.Slug);
        string? solution = miner.Solution(example.GeometryId, example.Snapshot);

        if (firings.Count == 0 || solution is null)
            return null;

        return new PracticePositionDto(
            Id: $"{example.Slug}-{Hex(Fingerprint(example))[..10]}",
            GeometryId: example.GeometryId,
            Minimality: example.Minimality.ToString(),
            AlsoFires: example.AlsoFires,
            Values: example.Snapshot.Values,
            Cells: TechniqueMapper.ToCellDtos(example.Snapshot),
            Solution: solution,
            Firings: [.. firings.Select(TechniqueMapper.ToFiring)],
            Source: example.Source);
    }

    /// <summary>
    /// Picks a spread, verifying each candidate before accepting it.
    ///
    /// <para>
    /// Verification is the expensive half — it rebuilds the position and runs every cheaper
    /// technique on it — so it happens lazily, only on candidates the spread actually wants. The
    /// order is a greedy furthest-first over a small feature vector, which is enough to stop the
    /// list being five pictures of the same idea.
    /// </para>
    /// <para>
    /// What the vector cannot promise is that no two boards are the same picture, so that is a
    /// rule rather than a preference: one board per source puzzle, and none that <see
    /// cref="LookAlike"/> one already taken. It used to be a soft quota of two per puzzle, and
    /// the second was as often as not the next step of the same solve — the same digits with
    /// one candidate fewer, and the same conclusion. Neither does the rule bend when the pool
    /// runs low: a technique that cannot be given its count of different boards comes out short,
    /// which the run reports and the tests refuse, rather than padding the list with repeats.
    /// </para>
    /// </summary>
    private List<MinedExample> Choose(MinedExample[] found, int wanted, int maxVerified,
                                      CancellationToken cancellation)
    {
        var chosen = new List<MinedExample>();
        var taken = new List<int[]>();
        var sources = new HashSet<string>();

        // the whole pool stays on offer, because a rule that strikes out every relative of what
        // is taken would empty a pool cut short in advance while different boards sat outside
        // it; what is bounded instead is the expensive half, the verifying
        var pool = found.ToList();
        int verifications = 0;

        // puzzles a candidate has been verified from: the budget is spent a puzzle at a time, so
        // that it does not run out on the positions of the first few
        var tried = new HashSet<string>();

        // verified but not good enough yet, kept in case the stronger tier runs dry
        var fallbacks = new List<MinedExample>();

        bool Admissible(MinedExample candidate)
            => !sources.Contains(SourceOf(candidate)) &&
               !chosen.Any(c => LookAlike(c.Snapshot.Values, candidate.Snapshot.Values));

        void Take(MinedExample example)
        {
            chosen.Add(example);
            taken.Add(Features(example));
            sources.Add(SourceOf(example));

            pool.RemoveAll(c => !Admissible(c));
            fallbacks.RemoveAll(c => !Admissible(c));
        }

        foreach (var tier in new[] { Minimality.Minimal, Minimality.Focused, Minimality.Illustrative })
        {
            while (chosen.Count < wanted)
            {
                cancellation.ThrowIfCancellationRequested();

                var ready = fallbacks.Where(f => f.Minimality == tier).ToArray();
                if (ready.Length > 0)
                {
                    var take = Furthest(ready, taken, tried);
                    fallbacks.Remove(take);
                    Take(take);
                    continue;
                }

                if (pool.Count == 0 || verifications >= maxVerified)
                    break;

                // furthest from everything already chosen; everything left is a different picture
                var next = Furthest(pool, taken, tried);
                pool.Remove(next);
                verifications++;
                tried.Add(SourceOf(next));

                var verified = Verify(next);
                if (verified is null)
                    continue;

                if (verified.Minimality == tier)
                    Take(verified);
                else
                    fallbacks.Add(verified);
            }

            if (chosen.Count >= wanted)
                break;
        }

        return chosen;
    }

    private static MinedExample Furthest(
        IEnumerable<MinedExample> pool, List<int[]> taken, HashSet<string> tried)
        => pool
            .OrderBy(c => tried.Contains(SourceOf(c)) ? 1 : 0)
            .ThenByDescending(c => taken.Count == 0 ? 0 : taken.Min(t => Distance(t, Features(c))))
            .ThenBy(c => c.Instance.Eliminations.Count)
            .ThenBy(Fingerprint, StringComparer.Ordinal)
            .First();

    /// <summary>
    /// Confirms the position is proper and relabels the minimality claim to whatever it really
    /// supports. Returns null when the position cannot be trusted at all.
    /// </summary>
    private MinedExample? Verify(MinedExample example)
    {
        // a position with no solution, or with two, means something upstream was unsound - it is
        // certainly not something to teach from
        if (!miner.IsProper(example.GeometryId, example.Snapshot))
            return null;

        var (tier, alsoFires) = miner.Classify(
            example.GeometryId, example.Snapshot, example.Slug, example.Instance.Eliminations);

        return example with { Minimality = tier, AlsoFires = alsoFires };
    }

    /// <summary>
    /// What makes two examples of the same technique look different: which symbol it is about,
    /// whether the pattern lies along rows or columns, how much it eliminates, how far into the
    /// solve it is, how big the pattern is, how many digits it involves, and which puzzle it came
    /// from.
    /// </summary>
    private static int[] Features(MinedExample example)
    {
        var instance = example.Instance;

        int symbol = instance.Candidates.Count > 0 ? instance.Candidates[0].Symbol.Index : 0;

        int orientation = instance.Partitions
            .Select(p => p.Partition.Type)
            .Select(t => t == PartitionType.Row ? 1 : t == PartitionType.Column ? 2 : 3)
            .DefaultIfEmpty(0)
            .First();

        int size = instance.Cells.Select(n => n.Cell.Id)
            .Concat(instance.Candidates.Select(n => n.Cell.Id))
            .Distinct()
            .Count();

        int digits = instance.Candidates.Select(n => n.Symbol.Index).Distinct().Count();

        return
        [
            symbol,
            orientation,
            Math.Min(instance.Eliminations.Count, 4),
            example.Snapshot.Values.Count(c => c != PuzzleMapper.BlankChar) / 10,
            Math.Min(size, 8),
            Math.Min(digits, 4),
            // string.GetHashCode is randomised per process, so it made a different feature every
            // run; this one is the same number every time, which keeps the selection reproducible
            StableHash(SourceOf(example)) % 97,
        ];
    }

    /// <summary>
    /// How many candidates per technique are verified at the least. Verification rebuilds the
    /// position, brute-forces it and runs every cheaper technique on it, so it is by far the
    /// expensive half; the bound grows with how many positions are wanted.
    /// </summary>
    private const int MaxVerified = 60;

    private static string SourceOf(MinedExample example)
        => $"{example.Source.Collection}/{example.Source.Puzzle}";

    private static int Distance(int[] a, int[] b)
    {
        int distance = 0;
        for (int i = 0; i < a.Length && i < b.Length; i++)
            if (a[i] != b[i])
                distance++;
        return distance;
    }

    private static string Hex(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static int StableHash(string text)
        => BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0) & int.MaxValue;

    /// <summary>
    /// Two mined positions are the same example when the board and the eliminations agree — the
    /// same position is often reached from more than one corpus.
    /// </summary>
    private static string Fingerprint(MinedExample example)
        => string.Join('|',
            example.Slug,
            example.Snapshot.Values,
            string.Concat(example.Snapshot.Candidates),
            string.Join(',', example.Instance.Eliminations
                .Select(e => $"{e.Cell.Id}:{string.Concat(e.Symbols.Select(s => s.Value))}")));

    #endregion
}

/// <summary>
/// What one mining run ships: the worked examples, and the practice boards of every technique.
/// </summary>
public sealed record MinedSelection(
    TechniqueExampleFileDto Examples,
    IReadOnlyList<TechniquePracticeFileDto> Practice);
