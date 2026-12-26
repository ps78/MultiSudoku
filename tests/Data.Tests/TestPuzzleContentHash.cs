namespace SudokuLib.Data.Tests;

/// <summary>
/// Identity is the one thing in this store that fails quietly when it is wrong: a canonicaliser that
/// misses a difference stops deduplicating, and one that invents a difference merges two puzzles
/// that are not the same. So the cases below are about what must and must not change the hash.
/// </summary>
public class TestPuzzleContentHash
{
    private const string _type = "killer-9x9";
    private const string _givens = "000000000";

    #region What must not change the hash

    [Fact]
    public void TestTheOrderConstraintsAreListedInDoesNotMatter()
    {
        string first = Hash([Cage([1, 2, 3], 6), Cage([4, 5], 9)]);
        string second = Hash([Cage([4, 5], 9), Cage([1, 2, 3], 6)]);

        first.Should().Be(second);
    }

    [Fact]
    public void TestTheOrderOfJsonKeysDoesNotMatter()
    {
        string first = Hash([Constraint("killer-cage", [1, 2], """{"sum":6,"colour":"red"}""")]);
        string second = Hash([Constraint("killer-cage", [1, 2], """{"colour":"red","sum":6}""")]);

        first.Should().Be(second);
    }

    [Fact]
    public void TestJsonWhitespaceDoesNotMatter()
    {
        string first = Hash([Constraint("killer-cage", [1, 2], """{"sum":6}""")]);
        string second = Hash([Constraint("killer-cage", [1, 2], "{ \"sum\" : 6 }")]);

        first.Should().Be(second);
    }

    [Fact]
    public void TestTheOrderOfCellsInAnUnorderedConstraintDoesNotMatter()
    {
        // a cage is a set; drawing it in a different order is the same cage
        Hash([Cage([3, 1, 2], 6)]).Should().Be(Hash([Cage([1, 2, 3], 6)]));
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("1 3")]
    [InlineData("1\n0\n3")]
    public void TestHowAnEmptyCellIsWrittenDoesNotMatter(string givens)
    {
        PuzzleContentHash.Compute(_type, givens, null, [])
            .Should().Be(PuzzleContentHash.Compute(_type, "103", null, []));
    }

    #endregion
    #region What must change the hash

    [Fact]
    public void TestTheOrderOfCellsInAnOrderedConstraintMatters()
    {
        // a thermometer read from the other end is a different thermometer
        Hash([Constraint("thermo", [1, 2, 3])])
            .Should().NotBe(Hash([Constraint("thermo", [3, 2, 1])]));
    }

    [Fact]
    public void TestAnUnknownKindIsTreatedAsOrdered()
    {
        Hash([Constraint("some-future-kind", [1, 2, 3])])
            .Should().NotBe(Hash([Constraint("some-future-kind", [3, 2, 1])]));
    }

    [Fact]
    public void TestDifferentCluesAreDifferentPuzzles()
    {
        PuzzleContentHash.Compute(_type, "103", null, [])
            .Should().NotBe(PuzzleContentHash.Compute(_type, "203", null, []));
    }

    [Fact]
    public void TestTheSameCluesUnderADifferentTypeAreDifferentPuzzles()
    {
        PuzzleContentHash.Compute("classic-9x9", "103", null, [])
            .Should().NotBe(PuzzleContentHash.Compute("killer-9x9", "103", null, []));
    }

    [Fact]
    public void TestAnAlphabetOverrideIsPartOfIdentity()
    {
        // the same characters mean different things under a different alphabet
        PuzzleContentHash.Compute(_type, "103", "ABC", [])
            .Should().NotBe(PuzzleContentHash.Compute(_type, "103", null, []));
    }

    [Fact]
    public void TestAConstraintsParametersArePartOfIdentity()
    {
        Hash([Cage([1, 2], 6)]).Should().NotBe(Hash([Cage([1, 2], 7)]));
    }

    #endregion
    #region The canonical form itself

    [Fact]
    public void TestTheCanonicalFormIsTheOneTheHashCommitsTo()
    {
        // pinned deliberately: a change here changes every stored puzzle's identity, so it should
        // have to be made on purpose rather than fall out of a refactor
        string canonical = PuzzleContentHash.Canonical(_type, "1.0", null, [Cage([3, 1, 2], 6)]);

        canonical.Should().Be("killer-9x9\n100\n\nkiller-cage|1,2,3||{\"sum\":6}");
    }

    [Fact]
    public void TestTheHashIsLowercaseHexSha256()
    {
        string hash = Hash([]);

        hash.Should().HaveLength(64);
        hash.Should().MatchRegex("^[0-9a-f]+$");
    }

    [Fact]
    public void TestThePublicIdIsThePrefixOfTheHash()
    {
        string hash = Hash([]);

        PuzzleContentHash.PublicIdFor(hash).Should().Be(hash[..16]);
    }

    [Fact]
    public void TestHashingAnEntityAgreesWithHashingItsParts()
    {
        var puzzle = new Puzzle { PuzzleTypeId = _type, Givens = "103" };
        puzzle.Constraints.Add(Cage([1, 2], 6));

        PuzzleContentHash.Compute(puzzle)
            .Should().Be(PuzzleContentHash.Compute(_type, "103", null, puzzle.Constraints));
    }

    #endregion
    #region Private and protected members

    private static string Hash(IEnumerable<PuzzleConstraint> constraints) =>
        PuzzleContentHash.Compute(_type, _givens, null, constraints);

    private static PuzzleConstraint Constraint(string kind, int[] cells, string? parameters = null) =>
        new() { Kind = kind, Cells = [.. cells], Parameters = parameters };

    private static PuzzleConstraint Cage(int[] cells, int sum) =>
        Constraint("killer-cage", cells, $$"""{"sum":{{sum}}}""");

    #endregion
}
