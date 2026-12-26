using Microsoft.Extensions.Logging.Abstractions;
using SudokuLib.Data;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Who may sign in, and what they are allowed to do.
/// <para>
/// The properties worth pinning are the ones that are expensive to get wrong in opposite
/// directions: an address that reaches two rows, a disabled account that can still act for a year,
/// and a change that leaves nobody able to administer the installation at all.
/// </para>
/// </summary>
public class TestAccountEditor : IDisposable
{
    #region Fields

    private readonly string _userPath;
    private readonly List<UserDbContext> _contexts = [];

    public TestAccountEditor() =>
        _userPath = Path.Combine(Path.GetTempPath(), $"multisudoku-accounts-{Guid.NewGuid():N}.user.db");

    public void Dispose()
    {
        foreach (var context in _contexts)
            context.Dispose();

        PuzzleDatabase.ReleaseConnections(_userPath);

        foreach (string file in new[] { _userPath, _userPath + "-wal", _userPath + "-shm" })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not fail a test run
            }
        }
    }

    #endregion
    #region Adding

    [Fact]
    public async Task TestSomebodyWithAnAddressCanSignIn()
    {
        var account = await Accounts().CreateAsync(new AccountRequestDto("Player", "Player@Example.com"));

        account.Id.Should().Be("player");
        account.Name.Should().Be("Player");

        // stored in the one form, because the unique index protects what was stored and nothing else
        account.Email.Should().Be("player@example.com");
        account.Enabled.Should().BeTrue();
        account.InvitedAt.Should().NotBeNull();
        account.IsAdmin.Should().BeFalse();
        account.Solved.Should().Be(0);
        account.Devices.Should().Be(0);
    }

    [Fact]
    public async Task TestSomebodyWithoutAnAddressIsAHouseholdPlayer()
    {
        var account = await Accounts().CreateAsync(new AccountRequestDto("Friend"));

        account.Email.Should().BeNull();

        // never invited, so never able to sign in: the row is chosen from a list on a machine
        // nobody outside the house can reach, which is what an installation starts with
        account.InvitedAt.Should().BeNull();
        account.Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task TestAnAddressReachesOneAccount()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com"));

        var again = async () => await Accounts()
            .CreateAsync(new AccountRequestDto("Somebody", "Player@Example.com"));

        // the same mailbox spelt differently is the same mailbox, which is exactly the case a
        // unique index on its own would let through
        await again.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("", "player@example.com")]
    [InlineData("   ", "player@example.com")]
    [InlineData("Player", "player")]
    [InlineData("Player", "player@nowhere")]
    public async Task TestSomethingThatCouldNotBeAnAccountIsRefused(string name, string email)
    {
        var adding = async () => await Accounts().CreateAsync(new AccountRequestDto(name, email));

        await adding.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestTwoPeopleWithOneNameAreTwoAccounts()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com"));
        var second = await Accounts().CreateAsync(new AccountRequestDto("Player", "player@elsewhere.com"));

        // the second must not inherit the first one's results, which is what sharing an id would do
        second.Id.Should().Be("player-2");
    }

    #endregion
    #region Changing

    [Fact]
    public async Task TestOnlyWhatIsGivenIsWritten()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));

        var changed = await Accounts().UpdateAsync("player", new AccountUpdateDto(Name: "Player S"));

        changed.Name.Should().Be("Player S");

        // a screen that edits one thing sends one thing, and must not write back a stale copy of
        // everything else it happened to be holding
        changed.Email.Should().Be("player@example.com");
        changed.IsAdmin.Should().BeTrue();
        changed.Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task TestTheIdDoesNotFollowTheName()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com"));

        var changed = await Accounts().UpdateAsync("player", new AccountUpdateDto(Name: "Somebody Else"));

        // their results name them by id, so a rename that moved it would be a rename that lost them
        changed.Id.Should().Be("player");
    }

    [Fact]
    public async Task TestGivingAnAddressToSomebodyWhoHadNone()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Friend"));

        var changed = await Accounts().UpdateAsync(
            "friend", new AccountUpdateDto(Email: "friend@example.com"));

        changed.Email.Should().Be("friend@example.com");

        // the date they were first given a way in, which is now
        changed.InvitedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task TestChangingAnAddressDoesNotMoveTheDateTheyJoined()
    {
        var created = await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com"));

        var changed = await Accounts().UpdateAsync(
            "player", new AccountUpdateDto(Email: "player@elsewhere.com"));

        changed.Email.Should().Be("player@elsewhere.com");
        changed.InvitedAt.Should().Be(created.InvitedAt);
    }

    [Fact]
    public async Task TestAnAddressSomebodyElseHasIsRefused()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com"));
        await Accounts().CreateAsync(new AccountRequestDto("Friend", "friend@example.com"));

        var stealing = async () => await Accounts()
            .UpdateAsync("friend", new AccountUpdateDto(Email: "player@example.com"));

        await stealing.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestSavingAnAddressUnchangedIsNotAClash()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com"));

        // a form posts every field it holds; saving one back as it was must not read as a collision
        // with the row it came from
        var changed = await Accounts().UpdateAsync(
            "player", new AccountUpdateDto(Name: "Player", Email: "Player@Example.com"));

        changed.Email.Should().Be("player@example.com");
    }

    [Fact]
    public async Task TestChangingSomebodyWhoIsNotThere()
    {
        var changing = async () => await Accounts()
            .UpdateAsync("nobody", new AccountUpdateDto(Name: "Nobody"));

        await changing.Should().ThrowAsync<KeyNotFoundException>();
    }

    #endregion
    #region The last administrator

    [Fact]
    public async Task TestTheOnlyAdministratorCannotBeDisabled()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));

        var locking = async () => await Accounts()
            .UpdateAsync("player", new AccountUpdateDto(Enabled: false));

        // an installation with nobody who can administer it can only be repaired by hand on the Pi
        await locking.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestTheOnlyAdministratorCannotStopBeingOne()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));

        var locking = async () => await Accounts()
            .UpdateAsync("player", new AccountUpdateDto(IsAdmin: false));

        await locking.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestAnAdministratorCanStepDownOnceThereIsAnother()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));
        await Accounts().CreateAsync(new AccountRequestDto("Friend", "friend@example.com", IsAdmin: true));

        var changed = await Accounts().UpdateAsync("player", new AccountUpdateDto(IsAdmin: false));

        changed.IsAdmin.Should().BeFalse();
    }

    [Fact]
    public async Task TestADisabledAdministratorDoesNotCountAsTheOther()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));
        await Accounts().CreateAsync(new AccountRequestDto("Friend", "friend@example.com", IsAdmin: true));
        await Accounts().UpdateAsync("friend", new AccountUpdateDto(Enabled: false));

        var locking = async () => await Accounts()
            .UpdateAsync("player", new AccountUpdateDto(Enabled: false));

        // somebody who cannot sign in cannot administer anything, so they are not the spare
        await locking.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestSomebodyWhoIsNotAnAdministratorIsNotProtected()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));
        await Accounts().CreateAsync(new AccountRequestDto("Friend", "friend@example.com"));

        var changed = await Accounts().UpdateAsync("friend", new AccountUpdateDto(Enabled: false));

        changed.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task TestAStoreWithNoAdministratorCanStillBeChanged()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Friend", "friend@example.com"));

        // a store being set up has nobody to protect, and refusing the first change to it would make
        // setting one up impossible
        var changed = await Accounts().UpdateAsync("friend", new AccountUpdateDto(Enabled: false));

        changed.Enabled.Should().BeFalse();
    }

    #endregion
    #region Listing

    [Fact]
    public async Task TestTheListingShowsEverybody()
    {
        await Accounts().CreateAsync(new AccountRequestDto("Player", "player@example.com", IsAdmin: true));
        await Accounts().CreateAsync(new AccountRequestDto("Friend"));
        await Accounts().UpdateAsync("friend", new AccountUpdateDto(Enabled: false));

        var listed = await Accounts().GetAccountsAsync();

        listed.Should().HaveCount(2);
        listed.Single(a => a.Id == "player").IsAdmin.Should().BeTrue();

        // a disabled row is shown rather than hidden: it is how somebody is let back in
        listed.Single(a => a.Id == "friend").Enabled.Should().BeFalse();
    }

    #endregion
    #region Private and protected members

    private AccountEditor Accounts() => new(Users(), NullLogger<AccountEditor>.Instance);

    private UserDbContext Users()
    {
        var context = UserDatabase.Open(_userPath);

        if (_contexts.Count == 0)
            UserDatabase.Migrate(context);

        _contexts.Add(context);

        return context;
    }

    #endregion
}
