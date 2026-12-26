namespace SudokuLib.Data.Tests;

public class TestConstraintKinds
{
    [Fact]
    public void TestSlugsAreUnique()
    {
        var slugs = ConstraintKinds.All.Select(k => k.Slug).ToList();
        slugs.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("thermo")]
    [InlineData("arrow")]
    [InlineData("inequality")]
    public void TestKindsWithAFixedEndAreOrdered(string slug)
    {
        ConstraintKinds.IsOrdered(slug).Should().BeTrue();
    }

    [Theory]
    [InlineData("killer-cage")]
    [InlineData("palindrome")]
    [InlineData("whisper")]
    [InlineData("kropki-black")]
    public void TestKindsThatReadTheSameBothWaysAreNotOrdered(string slug)
    {
        ConstraintKinds.IsOrdered(slug).Should().BeFalse();
    }

    [Fact]
    public void TestAnUnknownKindIsTreatedAsOrdered()
    {
        // the conservative direction: assuming order matters can only split two puzzles that are in
        // fact the same, while assuming it does not could merge two that differ
        ConstraintKinds.IsOrdered("a-kind-invented-after-this-was-written").Should().BeTrue();
    }

    [Fact]
    public void TestAnUnknownKindIsNotFound()
    {
        ConstraintKinds.IsKnown("no-such-kind").Should().BeFalse();
        ConstraintKinds.Find("no-such-kind").Should().BeNull();
    }

    [Fact]
    public void TestOutsideCluesTargetAnAnchor()
    {
        ConstraintKinds.Find("sandwich")?.Target.Should().Be(ConstraintTarget.Anchor);
        ConstraintKinds.Find("killer-cage")?.Target.Should().Be(ConstraintTarget.Cells);
    }
}
