using System.Globalization;

namespace SudokuLib.Data.Tests;

/// <summary>
/// The normal form an address is stored and compared in. It decides who somebody is, so the cases
/// here are the cases where two spellings must reach one player.
/// </summary>
public class TestEmailAddresses
{
    [Theory]
    [InlineData("player@example.com", "player@example.com")]
    [InlineData("Player@Example.Com", "player@example.com")]
    [InlineData("  player@example.com  ", "player@example.com")]
    [InlineData("\tPLAYER@EXAMPLE.COM\r\n", "player@example.com")]
    public void TestNormalisingTrimsAndLowercases(string typed, string expected) =>
        EmailAddresses.Normalise(typed).Should().Be(expected);

    [Fact]
    public void TestTheNormalFormDoesNotDependOnTheMachinesCulture()
    {
        string? normalised = null;

        // On a thread of its own, and joined, rather than by setting the culture here and putting it
        // back afterwards: xUnit runs tests on pool threads, so a culture set on this one is a
        // culture some unrelated test may find itself running under. That is a flake that appears
        // in a different test every few runs, which is the worst kind to be handed.
        var thread = new Thread(() =>
        {
            // Turkish lowercases I to a dotless ı. A host configured this way would normalise an
            // address to something no other host agrees with, and the same person would fail to
            // match themselves depending on which machine answered.
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            normalised = EmailAddresses.Normalise("PLAYER@INBOX.COM");
        });

        thread.Start();
        thread.Join();

        normalised.Should().Be("player@inbox.com");
    }

    [Theory]
    [InlineData("player@example.com")]
    [InlineData("first.last+tag@sub.example.co.uk")]
    [InlineData("  Player@Example.com ")]
    public void TestAnOrdinaryAddressIsPlausible(string email) =>
        EmailAddresses.IsPlausible(email).Should().BeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("player")]                  // no @ at all
    [InlineData("player@")]                 // nothing to send to
    [InlineData("@example.com")]            // nobody to send to
    [InlineData("player@@example.com")]     // two of them
    [InlineData("player@example")]          // no dot in the domain
    [InlineData("player@.com")]             // domain starts with the dot
    [InlineData("player@example.")]         // and ends with it
    [InlineData("player example@x.com")]    // a space somebody did not mean
    public void TestSendingToThisWouldBePointless(string? email) =>
        EmailAddresses.IsPlausible(email).Should().BeFalse();

    [Fact]
    public void TestAnAddressTooLongToStoreIsRefusedRatherThanTruncated()
    {
        string local = new('a', EmailAddresses.MaxLength);

        // the alternative is a silently shortened address, which is a login nobody can ever use
        // again and a row that looks like somebody else's
        EmailAddresses.IsPlausible($"{local}@example.com").Should().BeFalse();
    }
}
