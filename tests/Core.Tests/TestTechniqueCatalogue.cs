namespace SudokuLib.Tests;

/// <summary>
/// Pins the prose half of the catalogue: every technique is explained, and the ids the
/// explanation pages are reached by do not move.
/// </summary>
public class TestTechniqueCatalogue
{
    #region Shared

    private static ISolverStrategy[] All => [.. StrategyFactory.Create()];

    /// <summary>
    /// Every slug, sorted. These appear in urls, so a rename has to be a deliberate edit to this
    /// list rather than a side effect of renaming a class or tidying a display name.
    /// </summary>
    private static readonly string[] Slugs =
    [
        "als-xz",
        "bivalue-universal-grave",
        "block-line-interaction",
        "contradiction-chain",
        "cross-hatching",
        "double-implication-chain",
        "empty-rectangle",
        "finned-swordfish",
        "finned-x-wing",
        "full-house",
        "hidden-pair",
        "hidden-quadruple",
        "hidden-single",
        "hidden-triple",
        "hidden-unique-rectangle",
        "jellyfish",
        "line-block-interaction",
        "long-string-kite",
        "naked-pair",
        "naked-quadruple",
        "naked-single",
        "naked-triple",
        "remote-pair",
        "simple-colouring",
        "skyscraper",
        "swordfish",
        "turbot-fish",
        "two-string-kite",
        "unique-rectangle-type-1",
        "unique-rectangle-type-2",
        "unique-rectangle-type-3",
        "unique-rectangle-type-4",
        "unique-rectangle-type-5",
        "w-wing",
        "wxyz-wing",
        "x-chain",
        "x-wing",
        "xy-chain",
        "xy-wing",
        "xyz-wing",
    ];

    /// <summary>
    /// Every name, by slug. A name is what the Learn page, the practice screens, the builder's
    /// rating breakdown and the list of techniques a player knows all show, and it is also the key
    /// <c>Rating.StrategyCounts</c> is stored under — so renaming one is a change to three million
    /// stored ratings, not a copy edit, and has to come with a migration that re-keys them the way
    /// <c>OneNamePerTechnique</c> did.
    /// </summary>
    private static readonly Dictionary<string, string> Names = new()
    {
        ["als-xz"] = "ALS-XZ",
        ["bivalue-universal-grave"] = "Bi-value universal grave",
        ["block-line-interaction"] = "Block-line interaction",
        ["contradiction-chain"] = "Contradiction chain",
        ["cross-hatching"] = "Cross-hatching",
        ["double-implication-chain"] = "Double implication chain",
        ["empty-rectangle"] = "Empty rectangle",
        ["finned-swordfish"] = "Finned swordfish",
        ["finned-x-wing"] = "Finned X-Wing",
        ["full-house"] = "Full house",
        ["hidden-pair"] = "Hidden pair",
        ["hidden-quadruple"] = "Hidden quadruple",
        ["hidden-single"] = "Hidden single",
        ["hidden-triple"] = "Hidden triple",
        ["hidden-unique-rectangle"] = "Hidden unique rectangle",
        ["jellyfish"] = "Jellyfish",
        ["line-block-interaction"] = "Line-block interaction",
        ["long-string-kite"] = "Long string kite",
        ["naked-pair"] = "Naked pair",
        ["naked-quadruple"] = "Naked quadruple",
        ["naked-single"] = "Naked single",
        ["naked-triple"] = "Naked triple",
        ["remote-pair"] = "Remote pair",
        ["simple-colouring"] = "Simple colouring",
        ["skyscraper"] = "Skyscraper",
        ["swordfish"] = "Swordfish",
        ["turbot-fish"] = "Turbot fish",
        ["two-string-kite"] = "2-string kite",
        ["unique-rectangle-type-1"] = "Unique rectangle type 1",
        ["unique-rectangle-type-2"] = "Unique rectangle type 2",
        ["unique-rectangle-type-3"] = "Unique rectangle type 3",
        ["unique-rectangle-type-4"] = "Unique rectangle type 4",
        ["unique-rectangle-type-5"] = "Unique rectangle type 5",
        ["w-wing"] = "W-Wing",
        ["wxyz-wing"] = "WXYZ-Wing",
        ["x-chain"] = "X-Chain",
        ["x-wing"] = "X-Wing",
        ["xy-chain"] = "XY-Chain",
        ["xy-wing"] = "XY-Wing",
        ["xyz-wing"] = "XYZ-Wing",
    };

    #endregion
    #region Tests

    [Fact]
    public void TestEveryStrategyIsExplained()
    {
        var missing = All.Where(s => TechniqueCatalogue.TryGet(s) is null)
                         .Select(s => s.GetType().Name)
                         .ToArray();

        missing.Should().BeEmpty(
            "every discovered technique needs a TechniqueCatalogue entry or its page is blank");
    }

    [Fact]
    public void TestCatalogueDescribesNothingThatIsNotAStrategy()
    {
        var known = All.Select(s => s.GetType()).ToHashSet();

        TechniqueCatalogue.All.Keys.Should().OnlyContain(t => known.Contains(t));
    }

    [Fact]
    public void TestSlugsArePinned()
    {
        var actual = All.Select(TechniqueCatalogue.SlugOf).OrderBy(s => s, StringComparer.Ordinal);

        actual.Should().Equal(Slugs,
            "slugs appear in urls; changing one has to be a deliberate edit to this list");
    }

    [Fact]
    public void TestSlugsAreUnique()
    {
        var slugs = All.Select(TechniqueCatalogue.SlugOf).ToArray();

        slugs.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [MemberData(nameof(Techniques))]
    public void TestSlugIsUrlSafe(string typeName)
    {
        var info = Info(typeName);

        info.Slug.Should().MatchRegex("^[a-z0-9]+(-[a-z0-9]+)*$");
    }

    [Fact]
    public void TestNamesArePinned()
    {
        var actual = All.ToDictionary(TechniqueCatalogue.SlugOf, s => s.Name);

        actual.Should().Equal(Names,
            "a name is the key stored ratings count a technique under; changing one has to be a " +
            "deliberate edit to this list, and a migration");
    }

    /// <summary>
    /// Unique however a person might type or read them — two names that differ only in case,
    /// spacing or hyphens are the same name to anybody looking at a list.
    /// </summary>
    [Fact]
    public void TestNamesAreUnique()
    {
        var folded = All.Select(s => new string([.. s.Name.Where(char.IsLetterOrDigit)]).ToLowerInvariant());

        folded.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [MemberData(nameof(Techniques))]
    public void TestNameAndSummaryArePresent(string typeName)
    {
        var info = Info(typeName);

        All.Single(s => s.GetType().Name == typeName).Name.Should().NotBeNullOrWhiteSpace();
        info.Summary.Should().NotBeNullOrWhiteSpace();
        // a summary goes on a list row; anything longer belongs in the description
        info.Summary.Length.Should().BeLessThan(140);
    }

    [Theory]
    [MemberData(nameof(Techniques))]
    public void TestDescriptionIsSubstantial(string typeName)
    {
        var info = Info(typeName);

        // the description is the body of a page, not a restated summary
        info.Description.Should().NotBeNullOrWhiteSpace();
        info.Description.Length.Should().BeGreaterThan(200);
        info.Description.Should().NotBe(info.Summary);
    }

    [Theory]
    [MemberData(nameof(Techniques))]
    public void TestReferenceUrlIsAbsolute(string typeName)
    {
        var info = Info(typeName);

        info.ReferenceUrl.Should().NotBeNull();
        Uri.TryCreate(info.ReferenceUrl, UriKind.Absolute, out var uri).Should().BeTrue();
        uri!.Scheme.Should().Be(Uri.UriSchemeHttps);
    }

    #endregion
    #region Private members

    public static TheoryData<string> Techniques
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var strategy in All)
                data.Add(strategy.GetType().Name);
            return data;
        }
    }

    private static TechniqueInfo Info(string typeName)
        => TechniqueCatalogue.For(All.Single(s => s.GetType().Name == typeName));

    #endregion
}
