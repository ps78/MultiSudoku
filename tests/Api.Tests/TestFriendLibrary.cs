using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Who counts whom as a friend.
/// <para>
/// What has to hold is the shape of the thing rather than any one call: a friendship is one row for
/// the pair however it came about, it is only ever made by both people saying yes, and saying no in
/// any form leaves nothing behind. <see cref="FriendLibrary.CanSeeAsync"/> is what the rest of the
/// application asks, so it is the one that is pinned hardest.
/// </para>
/// </summary>
public class TestFriendLibrary : IDisposable
{
    #region Fields

    private readonly string _path;
    private readonly UserDbContext _users;
    private readonly FriendLibrary _friends;

    public TestFriendLibrary()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-friends-{Guid.NewGuid():N}.user.db");

        _users = UserDatabase.Open(_path);
        UserDatabase.Migrate(_users);
        TestPlayers.Add(_users);

        // The player and the friend have no address; these are the ones a published host has
        Add("ada", "Ada Lovelace", "ada@example.com");
        Add("alan", "Alan Turing", "alan@example.com");
        Add("grace", "Grace Hopper", "grace@example.com", enabled: false);

        _friends = new FriendLibrary(_users);
    }

    public void Dispose()
    {
        _users.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);

        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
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
    #region Asking and answering

    [Fact]
    public async Task TestAskingLeavesARequestWaitingOnTheOtherSide()
    {
        var asked = await _friends.RequestAsync("player", "friend");

        asked.Relation.Should().Be(FriendRelation.Outgoing);
        asked.Name.Should().Be("Friend");

        var mine = await _friends.GetFriendsAsync("player");
        var theirs = await _friends.GetFriendsAsync("friend");

        mine.Outgoing.Should().ContainSingle().Which.Id.Should().Be("friend");
        theirs.Incoming.Should().ContainSingle().Which.Id.Should().Be("player");
        mine.Friends.Should().BeEmpty("asking is not being friends");
    }

    [Fact]
    public async Task TestAskingBackIsSayingYes()
    {
        await _friends.RequestAsync("player", "friend");

        var answered = await _friends.RequestAsync("friend", "player");

        answered.Relation.Should().Be(FriendRelation.Friend);

        (await _friends.GetFriendsAsync("player")).Friends.Should().ContainSingle().Which.Id.Should().Be("friend");
        (await _friends.GetFriendsAsync("friend")).Friends.Should().ContainSingle().Which.Id.Should().Be("player");

        // one row for the pair, whoever asked and whoever answered
        _users.Friendships.Should().ContainSingle();
    }

    [Fact]
    public async Task TestAskingAgainChangesNothing()
    {
        await _friends.RequestAsync("player", "friend");
        var again = await _friends.RequestAsync("player", "friend");

        again.Relation.Should().Be(FriendRelation.Outgoing, "asking twice is not the other one saying yes");
        _users.Friendships.Should().ContainSingle();
    }

    [Fact]
    public async Task TestSayingNoLeavesNothingBehind()
    {
        await _friends.RequestAsync("player", "friend");

        await _friends.RemoveAsync("friend", "player");

        _users.Friendships.Should().BeEmpty();
        (await _friends.GetFriendsAsync("player")).Outgoing.Should().BeEmpty();

        // and either of them can start again from nothing
        (await _friends.RequestAsync("friend", "player")).Relation.Should().Be(FriendRelation.Outgoing);
    }

    [Fact]
    public async Task TestARequestCanBeWithdrawnAndAFriendshipEnded()
    {
        await _friends.RequestAsync("player", "ada");
        await _friends.RemoveAsync("player", "ada");
        _users.Friendships.Should().BeEmpty("withdrawn by the one who asked");

        await Befriend("player", "ada");
        await _friends.RemoveAsync("ada", "player");
        _users.Friendships.Should().BeEmpty("ended by either of them");

        // and undoing nothing is not an error
        await _friends.RemoveAsync("ada", "player");
    }

    [Fact]
    public async Task TestNobodyIsTheirOwnFriend()
    {
        var self = () => _friends.RequestAsync("player", "player");

        await self.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestAskingSomebodyWhoCannotAnswerIsRefused()
    {
        var nobody = () => _friends.RequestAsync("player", "nobody");
        var switchedOff = () => _friends.RequestAsync("player", "grace");

        await nobody.Should().ThrowAsync<KeyNotFoundException>();
        await switchedOff.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestAFriendSwitchedOffIsNotListedButNotForgotten()
    {
        await Befriend("player", "ada");

        var ada = _users.Players.Single(p => p.Id == "ada");
        ada.Enabled = false;
        await _users.SaveChangesAsync();

        (await _friends.GetFriendsAsync("player")).Friends.Should().BeEmpty();

        ada.Enabled = true;
        await _users.SaveChangesAsync();

        // let back in, and still friends: nothing had to be asked again
        (await _friends.GetFriendsAsync("player")).Friends.Should().ContainSingle();
    }

    #endregion
    #region Who may see whom

    [Fact]
    public async Task TestEverybodyCanSeeTheirOwnSolves()
    {
        (await _friends.CanSeeAsync("player", "player")).Should().BeTrue();
    }

    [Fact]
    public async Task TestOnlyAnAcceptedFriendshipLetsSomebodySee()
    {
        (await _friends.CanSeeAsync("player", "friend")).Should().BeFalse("strangers");

        await _friends.RequestAsync("player", "friend");
        (await _friends.CanSeeAsync("player", "friend")).Should().BeFalse("asked, not answered");
        (await _friends.CanSeeAsync("friend", "player")).Should().BeFalse();

        await _friends.RequestAsync("friend", "player");
        (await _friends.CanSeeAsync("player", "friend")).Should().BeTrue("both said yes");
        (await _friends.CanSeeAsync("friend", "player")).Should().BeTrue("and it goes both ways");
    }

    [Fact]
    public async Task TestTheCircleIsThePlayerAndTheirFriendsOnly()
    {
        await Befriend("player", "friend");
        await Befriend("player", "ada");
        await _friends.RequestAsync("player", "alan");
        await Befriend("friend", "alan");

        (await _friends.CircleOfAsync("player")).Should().BeEquivalentTo(["player", "friend", "ada"]);

        // a friend's friend is not a friend
        (await _friends.CircleOfAsync("ada")).Should().BeEquivalentTo(["ada", "player"]);
    }

    #endregion
    #region Finding somebody

    [Fact]
    public async Task TestANameIsFoundByAnyPartOfItWhateverTheCase()
    {
        var found = await _friends.SearchAsync("player", "LOVE");

        found.Should().ContainSingle().Which.Should().Be(
            new PlayerRelationDto("ada", "Ada Lovelace", FriendRelation.None));
    }

    [Fact]
    public async Task TestAnAddressIsFoundOnlyWhole()
    {
        (await _friends.SearchAsync("player", " Ada@Example.com "))
            .Should().ContainSingle().Which.Id.Should().Be("ada");

        // part of an address would be a way to read everybody's a letter at a time
        (await _friends.SearchAsync("player", "ada@")).Should().BeEmpty();
        (await _friends.SearchAsync("player", "@example.com")).Should().BeEmpty();
        (await _friends.SearchAsync("player", "example")).Should().BeEmpty("names only, without an @");
    }

    [Fact]
    public async Task TestTheSearchLeavesOutTheOneSearchingAndAnybodySwitchedOff()
    {
        (await _friends.SearchAsync("player", "player")).Should().BeEmpty();
        (await _friends.SearchAsync("player", "grace")).Should().BeEmpty();
        (await _friends.SearchAsync("player", "grace@example.com")).Should().BeEmpty();
    }

    [Fact]
    public async Task TestOneLetterIsNotASearch()
    {
        (await _friends.SearchAsync("player", "a")).Should().BeEmpty();
        (await _friends.SearchAsync("player", "  ")).Should().BeEmpty();
        (await _friends.SearchAsync("player", null)).Should().BeEmpty();
    }

    [Fact]
    public async Task TestEachMatchSaysWhereThingsStand()
    {
        await Befriend("player", "ada");
        await _friends.RequestAsync("player", "alan");
        await _friends.RequestAsync("friend", "player");

        // two letters at least to be a search
        var found = (await _friends.SearchAsync("player", "an"))
            .Concat(await _friends.SearchAsync("player", "ada"))
            .Concat(await _friends.SearchAsync("player", "friend"))
            .ToDictionary(p => p.Id, p => p.Relation);

        found["ada"].Should().Be(FriendRelation.Friend);
        found["alan"].Should().Be(FriendRelation.Outgoing);
        found["friend"].Should().Be(FriendRelation.Incoming);
    }

    #endregion
    #region Private and protected members

    private void Add(string id, string name, string? email, bool enabled = true)
    {
        _users.Players.Add(new Player
        {
            Id = id,
            Name = name,
            Email = email,
            Enabled = enabled,
            SortOrder = 900,
            CreatedAt = DateTimeOffset.UtcNow
        });

        _users.SaveChanges();
    }

    private async Task Befriend(string one, string other)
    {
        await _friends.RequestAsync(one, other);
        await _friends.RequestAsync(other, one);
    }

    #endregion
}
