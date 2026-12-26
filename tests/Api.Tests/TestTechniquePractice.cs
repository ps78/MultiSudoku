using System.Text.Json;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The practice boards: positions where a technique applies, served without the answer, and the
/// judge that tells a player whether their move was the technique's.
///
/// <para>
/// Two kinds of check. Each stored board is re-verified against the live engine the way each
/// worked example is — it is proper, its candidates never exclude the answer, the technique still
/// fires on it, and nothing it records as the technique's move contradicts the solution. And the
/// judge is exercised against the stored boards themselves, so it is tested on the data it will
/// actually be asked about.
/// </para>
/// </summary>
public class TestTechniquePractice : IClassFixture<TechniqueFixture>
{
    #region Fields

    private readonly TechniqueFixture _fixture;

    public TestTechniquePractice(TechniqueFixture fixture) => _fixture = fixture;

    /// <summary>Every practice board, as (slug, board id) pairs.</summary>
    public static TheoryData<string, string> Boards
    {
        get
        {
            var library = new TechniqueLibrary();
            var data = new TheoryData<string, string>();

            foreach (var strategy in StrategyFactory.Create())
                foreach (var position in library.PracticeFor(strategy))
                    data.Add(TechniqueCatalogue.SlugOf(strategy), position.Id);

            // an empty TheoryData fails the class rather than skipping it, and a repository that
            // has not been mined yet is a legitimate state
            if (data.Count == 0)
                data.Add("", "");

            return data;
        }
    }

    #endregion
    #region The files

    [Fact]
    public void TestPracticeIsInStepWithTheCatalogue()
    {
        foreach (var (slug, hash) in _fixture.Library.PracticeGeneratedAgainst)
            hash.Should().Be(TechniqueMapper.CatalogueHash(),
                $"'{slug}' was mined against another catalogue - re-run 'multisudoku mine-examples'");
    }

    [Fact]
    public void TestBoardIdsAreUniqueAcrossTheCatalogue()
    {
        var ids = StrategyFactory.Create()
            .SelectMany(s => _fixture.Library.PracticeFor(s))
            .Select(p => p.Id);

        ids.Should().OnlyHaveUniqueItems("a player's progress is kept by board id");
    }

    [Fact]
    public void TestNoBoardIsOneOfThePagesWorkedExamples()
    {
        foreach (var strategy in StrategyFactory.Create())
        {
            var shown = _fixture.Library.ExamplesFor(strategy)
                .Select(e => Board(e.Values, e.Cells))
                .ToHashSet();

            foreach (var position in _fixture.Library.PracticeFor(strategy))
                shown.Should().NotContain(Board(position.Values, position.Cells),
                    $"'{position.Id}' is solved in front of the player on the technique's own page");
        }
    }

    [Fact]
    public void TestEveryTechniqueHasItsFullCountOfBoards()
    {
        foreach (var strategy in StrategyFactory.Create())
            _fixture.Library.PracticeFor(strategy).Count.Should().Be(ExampleSelector.PracticePerTechnique,
                $"'{TechniqueCatalogue.SlugOf(strategy)}' should be practised on that many different boards");
    }

    /// <summary>
    /// No two boards of a technique are the same picture: not two from one source puzzle, and not
    /// two whose digits agree almost everywhere — which is what two steps of one solve look like, and
    /// what two puzzles of one of top1465's families look like a little way in. The worked examples
    /// count, because a practice board that is the page's own example a step later is a repeat too.
    /// </summary>
    [Fact]
    public void TestNoTwoBoardsOfATechniqueAreTheSamePicture()
    {
        foreach (var strategy in StrategyFactory.Create())
        {
            var boards = _fixture.Library.ExamplesFor(strategy)
                .Select(e => (e.Id, e.Values, e.Source))
                .Concat(_fixture.Library.PracticeFor(strategy).Select(p => (p.Id, p.Values, p.Source)))
                .ToArray();

            boards.Where(b => b.Source.Puzzle is not null)
                .Select(b => $"{b.Source.Collection}/{b.Source.Puzzle}")
                .Should().OnlyHaveUniqueItems(
                    $"'{TechniqueCatalogue.SlugOf(strategy)}' should take one board from any one puzzle");

            for (int i = 0; i < boards.Length; i++)
                for (int j = i + 1; j < boards.Length; j++)
                    ExampleSelector.LookAlike(boards[i].Values, boards[j].Values).Should().BeFalse(
                        $"'{boards[i].Id}' and '{boards[j].Id}' are the same digits in all but a few cells");
        }
    }

    [Fact]
    public void TestTheListingCountsThePracticeBoards()
    {
        foreach (var technique in _fixture.Library.GetTechniques())
        {
            var strategy = StrategyFactory.Create().First(s => TechniqueCatalogue.SlugOf(s) == technique.Slug);
            technique.PracticeCount.Should().Be(_fixture.Library.PracticeFor(strategy).Count);
        }
    }

    #endregion
    #region Every board, re-checked

    [Theory]
    [MemberData(nameof(Boards))]
    public void TestBoardIsProperAndItsSolutionIsTheSolution(string slug, string id)
    {
        if (slug.Length == 0)
            return; // nothing mined yet

        var position = Find(slug, id);

        var sudoku = _fixture.Puzzles.Create(position.GeometryId, position.Values, id);
        using (var lease = _fixture.Solvers.Rent(position.GeometryId))
            lease.Solver.Solve(sudoku, 2).Should().Be(1, "a board with two answers cannot be judged");

        sudoku.AsString(PuzzleMapper.BlankChar).Should().Be(position.Solution);

        // the marks the player is handed must never have already rubbed out the answer
        foreach (var cell in position.Cells)
            cell.Candidates.Should().Contain(position.Solution[cell.Id].ToString(),
                $"cell {cell.Id} of '{id}' is handed to the player without its own answer");
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void TestNothingTheTechniqueMakesContradictsTheSolution(string slug, string id)
    {
        if (slug.Length == 0)
            return;

        var position = Find(slug, id);
        position.Firings.Should().NotBeEmpty();

        foreach (var firing in position.Firings)
        {
            foreach (var change in firing.Eliminations)
                change.Symbols.Should().NotContain(position.Solution[change.CellId].ToString(),
                    $"'{id}' would tell a player that rubbing out an answer was the technique");

            foreach (var change in firing.Placements)
                change.Symbols.Should().Equal([position.Solution[change.CellId].ToString()]);
        }
    }

    /// <summary>
    /// Every move the technique makes on a board is accepted on its own, as the first move — not
    /// only the first candidate of the first firing. A unique rectangle type 1 clears two candidates
    /// from its fourth corner and a player can only rub them out one at a time, so whichever of the
    /// two comes first has to be enough.
    /// </summary>
    [Theory]
    [MemberData(nameof(Boards))]
    public void TestEveryMoveTheTechniqueMakesIsSpottedOnItsOwn(string slug, string id)
    {
        if (slug.Length == 0)
            return;

        var position = Find(slug, id);

        foreach (var firing in position.Firings)
        {
            foreach (var change in firing.Eliminations)
                foreach (string symbol in change.Symbols)
                    _fixture.Library.Check(slug, id, new PracticeMoveDto(change.CellId, symbol, "eliminate"))
                        .Verdict.Should().Be("Spotted",
                            $"rubbing {symbol} out of cell {change.CellId} is what the technique does on '{id}'");

            foreach (var change in firing.Placements)
                _fixture.Library.Check(slug, id, new PracticeMoveDto(change.CellId, change.Symbols[0], "place"))
                    .Verdict.Should().Be("Spotted",
                        $"placing {change.Symbols[0]} in cell {change.CellId} is what the technique does on '{id}'");
        }
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void TestTheTechniqueStillFiresOnItsBoard(string slug, string id)
    {
        if (slug.Length == 0)
            return;

        var position = Find(slug, id);

        var collector = new EvidenceCollector();
        var technique = StrategyFactory.Create()
            .Where(s => TechniqueCatalogue.SlugOf(s) == slug)
            .WithEvidence(collector)
            .First();

        var sudoku = _fixture.Puzzles.Create(position.GeometryId, null, id);
        Position.Restore(sudoku, Snapshot(position));

        sudoku.Apply(technique).Should().NotBeEmpty($"'{slug}' no longer fires on '{id}'");

        // some stored firing is one the technique still makes; not all of them need be found the
        // same way, since two strategies walk a Dictionary whose order is not contractual
        var live = collector.Instances.Select(Conclusion).ToHashSet();
        position.Firings.Select(Conclusion).Should().Contain(c => live.Contains(c));
    }

    #endregion
    #region What a player is sent

    [Fact]
    public void TestABoardAsServedCarriesNoAnswer()
    {
        var (slug, position) = AnyBoard();
        if (position is null)
            return;

        var board = _fixture.Library.GetPractice(slug).Boards.First(b => b.Id == position.Id);
        string json = JsonSerializer.Serialize(board, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.Should().NotContain("solution").And.NotContain("firings")
            .And.NotContain("annotations").And.NotContain("eliminations");
        board.Values.Should().Be(position.Values);
        board.Cells.Should().BeEquivalentTo(position.Cells);
    }

    [Fact]
    public void TestAnUnknownTechniqueOrBoardIsNotFound()
    {
        var unknownTechnique = () => _fixture.Library.GetPractice("no-such-technique");
        unknownTechnique.Should().Throw<KeyNotFoundException>();

        var (slug, position) = AnyBoard();
        if (position is null)
            return;

        var unknownBoard = () => _fixture.Library.Check(slug, "no-such-board",
            new PracticeMoveDto(0, "1", "eliminate"));
        unknownBoard.Should().Throw<KeyNotFoundException>();
    }

    #endregion
    #region Judging a move

    [Fact]
    public void TestRubbingOutWhatTheTechniqueRemovesIsSpotted()
    {
        var (slug, position) = AnyBoard(p => p.Firings.Any(f => f.Eliminations.Count > 0));
        if (position is null)
            return;

        var firing = position.Firings.First(f => f.Eliminations.Count > 0);
        var change = firing.Eliminations[0];

        var verdict = _fixture.Library.Check(slug, position.Id,
            new PracticeMoveDto(change.CellId, change.Symbols[0], "eliminate"));

        verdict.Verdict.Should().Be("Spotted");
        verdict.Firings.Should().Contain(f => f.Eliminations.Any(e =>
            e.CellId == change.CellId && e.Symbols.Contains(change.Symbols[0])),
            "a spotted move comes back with the pattern that made it, so the board can draw it");
    }

    [Fact]
    public void TestRubbingOutTheAnswerIsWrong()
    {
        var (slug, position) = AnyBoard();
        if (position is null)
            return;

        var cell = position.Cells[0];
        var verdict = _fixture.Library.Check(slug, position.Id,
            new PracticeMoveDto(cell.Id, position.Solution[cell.Id].ToString(), "eliminate"));

        verdict.Verdict.Should().Be("Wrong");
        verdict.Firings.Should().BeEmpty("a wrong move earns no look at the pattern");
    }

    [Fact]
    public void TestATrueEliminationTheTechniqueDoesNotMakeIsNotThis()
    {
        var (slug, position) = AnyBoard(p => OtherElimination(p) is not null);
        if (position is null)
            return;

        var (cellId, symbol) = OtherElimination(position)!.Value;
        var verdict = _fixture.Library.Check(slug, position.Id,
            new PracticeMoveDto(cellId, symbol, "eliminate"));

        verdict.Verdict.Should().Be("NotThis");
        verdict.Firings.Should().BeEmpty();
    }

    [Fact]
    public void TestPlacingAValueIsJudgedAgainstTheSolution()
    {
        var (slug, position) = AnyBoard(p => p.Firings.Any(f => f.Placements.Count > 0));
        if (position is null)
            return;

        var placement = position.Firings.First(f => f.Placements.Count > 0).Placements[0];

        _fixture.Library.Check(slug, position.Id,
                new PracticeMoveDto(placement.CellId, placement.Symbols[0], "place"))
            .Verdict.Should().Be("Spotted");

        var cell = position.Cells.First(c => c.Id == placement.CellId);
        string wrong = cell.Candidates.FirstOrDefault(c => c != placement.Symbols[0])
                       ?? (placement.Symbols[0] == "1" ? "2" : "1");

        _fixture.Library.Check(slug, position.Id, new PracticeMoveDto(placement.CellId, wrong, "place"))
            .Verdict.Should().Be("Wrong");
    }

    [Fact]
    public void TestAMoveOnAFilledCellOrOfNoKnownKindIsRefused()
    {
        var (slug, position) = AnyBoard(p => p.Values.Any(c => c != PuzzleMapper.BlankChar));
        if (position is null)
            return;

        int filled = position.Values.IndexOf(position.Values.First(c => c != PuzzleMapper.BlankChar));
        var onAFilledCell = () => _fixture.Library.Check(slug, position.Id,
            new PracticeMoveDto(filled, "1", "eliminate"));
        onAFilledCell.Should().Throw<ArgumentException>();

        var cell = position.Cells[0];
        var ofNoKind = () => _fixture.Library.Check(slug, position.Id,
            new PracticeMoveDto(cell.Id, cell.Candidates[0], "guess"));
        ofNoKind.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TestAHintIsTheShapeWithoutTheArgumentOrTheConclusion()
    {
        var (slug, position) = AnyBoard(p => p.Firings[0].Annotations.Candidates.Count > 0);
        if (position is null)
            return;

        var hint = _fixture.Library.Hint(slug, position.Id);

        hint.Shape.Partitions.Should().BeEmpty();
        hint.Shape.Links.Should().BeEmpty();
        hint.Shape.Candidates.Should().NotContain(n => n.Role == "Target" || n.Role == "Witness");

        var firing = position.Firings[0].Annotations;
        hint.Shape.Cells.Should().BeSubsetOf(firing.Cells);
        hint.Shape.Candidates.Should().BeSubsetOf(firing.Candidates);
    }

    [Fact]
    public void TestTheAnswerIsEveryPlaceTheTechniqueApplies()
    {
        var (slug, position) = AnyBoard();
        if (position is null)
            return;

        _fixture.Library.Answer(slug, position.Id).Should().BeEquivalentTo(position.Firings);
    }

    #endregion
    #region Private members

    private PracticePositionDto Find(string slug, string id)
    {
        var strategy = StrategyFactory.Create().First(s => TechniqueCatalogue.SlugOf(s) == slug);
        return _fixture.Library.PracticeFor(strategy).First(p => p.Id == id);
    }

    /// <summary>The first stored board that satisfies a condition, or none when nothing is mined.</summary>
    private (string Slug, PracticePositionDto? Position) AnyBoard(
        Func<PracticePositionDto, bool>? condition = null)
    {
        foreach (var strategy in StrategyFactory.Create())
            foreach (var position in _fixture.Library.PracticeFor(strategy))
                if (condition is null || condition(position))
                    return (TechniqueCatalogue.SlugOf(strategy), position);

        return ("", null);
    }

    /// <summary>
    /// A candidate on the board that is not the cell's answer and that no firing removes: a true
    /// elimination, but not this technique's.
    /// </summary>
    private static (int CellId, string Symbol)? OtherElimination(PracticePositionDto position)
    {
        var made = position.Firings
            .SelectMany(f => f.Eliminations)
            .SelectMany(e => e.Symbols.Select(s => (e.CellId, s)))
            .ToHashSet();

        foreach (var cell in position.Cells)
            foreach (var symbol in cell.Candidates)
                if (symbol != position.Solution[cell.Id].ToString() && !made.Contains((cell.Id, symbol)))
                    return (cell.Id, symbol);

        return null;
    }

    private static string Board(string values, IReadOnlyList<CellStateDto> cells)
        => values + "|" + string.Join(',', cells.OrderBy(c => c.Id).Select(c => $"{c.Id}:{string.Concat(c.Candidates)}"));

    private static PositionSnapshot Snapshot(PracticePositionDto position)
    {
        var candidates = new string[position.Values.Length];
        Array.Fill(candidates, string.Empty);

        foreach (var cell in position.Cells)
            candidates[cell.Id] = string.Concat(cell.Candidates);

        return new PositionSnapshot(position.Values, candidates);
    }

    /// <summary>What a firing changes, as one comparable string.</summary>
    private static string Conclusion(TechniqueFiringDto firing)
        => string.Join(';',
            firing.Eliminations.SelectMany(e => e.Symbols.Select(s => $"-{e.CellId}:{s}")).Order(StringComparer.Ordinal)
                .Concat(firing.Placements.SelectMany(p => p.Symbols.Select(s => $"+{p.CellId}:{s}")).Order(StringComparer.Ordinal)));

    private static string Conclusion(PatternInstance instance)
        => Conclusion(TechniqueMapper.ToFiring(instance));

    #endregion
}
