namespace SudokuLib.Data.Tests;

/// <summary>
/// The schema that turns a player from somebody chosen off a list into somebody who can prove they
/// are themselves: the address that identifies them, the sessions that remember them, and the codes
/// that let them in.
/// </summary>
public class TestPlayerAuthentication
{
    #region The address

    [Fact]
    public async Task TestTwoPlayersCannotShareAnAddress()
    {
        using var db = new SqliteUserTestDatabase();

        db.Context.Players.Add(NewPlayer("player", "player@example.com"));
        await db.Context.SaveChangesAsync();

        db.Context.Players.Add(NewPlayer("player2", "player@example.com"));

        // one mailbox reaching two rows is one person with two sets of solves, and which one they
        // land in would depend on which row a query happened to see first
        var saving = async () => await db.Context.SaveChangesAsync();
        await saving.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task TestAnyNumberOfPlayersMayHaveNoAddress()
    {
        using var db = new SqliteUserTestDatabase();

        db.Context.Players.Add(NewPlayer("player", email: null));
        db.Context.Players.Add(NewPlayer("friend", email: null));
        db.Context.Players.Add(NewPlayer("guest", email: null));

        await db.Context.SaveChangesAsync();

        // the unique index constrains the addresses without requiring one, because SQL does not
        // treat two nulls as equal. That is what lets household rows stand unclaimed on
        // an installation nobody has published.
        using var fresh = db.NewContext();
        fresh.Players.Count(p => p.Email == null).Should().Be(3);
    }

    [Fact]
    public async Task TestTheStoreProtectsTheNormalFormAndOnlyThat()
    {
        using var db = new SqliteUserTestDatabase();

        db.Context.Players.Add(NewPlayer("player", "player@example.com"));
        db.Context.Players.Add(NewPlayer("impostor", "Player@Example.com"));

        await db.Context.SaveChangesAsync();

        // Deliberately pinned: the index compares what was stored, so two spellings of one mailbox
        // insert happily. Normalising is therefore the write path's job and not the database's, and
        // a write that forgets to call EmailAddresses.Normalise creates exactly the duplicate the
        // index exists to prevent. Phase 2 has one place that writes an address, for this reason.
        using var fresh = db.NewContext();
        fresh.Players.Count().Should().Be(2);
    }


    #endregion
    #region Sessions

    [Fact]
    public async Task TestTwoSessionsCannotShareAToken()
    {
        using var db = new SqliteUserTestDatabase();
        db.Context.Players.Add(NewPlayer("player", "player@example.com"));
        db.Context.Players.Add(NewPlayer("friend", "friend@example.com"));
        await db.Context.SaveChangesAsync();

        db.Context.PlayerSessions.Add(NewSession("player", "aa11"));
        await db.Context.SaveChangesAsync();

        db.Context.PlayerSessions.Add(NewSession("friend", "aa11"));

        // the token is the identity: two rows sharing one makes "who is this" a question with two
        // answers, and the wrong answer is somebody else's account
        var saving = async () => await db.Context.SaveChangesAsync();
        await saving.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task TestOnePlayerMayBeSignedInOnSeveralDevices()
    {
        using var db = new SqliteUserTestDatabase();
        db.Context.Players.Add(NewPlayer("player", "player@example.com"));
        await db.Context.SaveChangesAsync();

        db.Context.PlayerSessions.Add(NewSession("player", "phone", label: "iPhone, Safari"));
        db.Context.PlayerSessions.Add(NewSession("player", "laptop", label: "Windows, Firefox"));
        await db.Context.SaveChangesAsync();

        // the whole point of a row per device: signing in on the laptop must not sign out the phone
        using var fresh = db.NewContext();
        fresh.PlayerSessions.Where(s => s.PlayerId == "player")
             .Select(s => s.Label)
             .Should().BeEquivalentTo(["iPhone, Safari", "Windows, Firefox"]);
    }

    [Fact]
    public async Task TestDeletingAPlayerTakesTheirSessionsWithThem()
    {
        using var db = new SqliteUserTestDatabase();
        db.Context.Players.Add(NewPlayer("player", "player@example.com"));
        await db.Context.SaveChangesAsync();

        db.Context.PlayerSessions.Add(NewSession("player", "phone"));
        await db.Context.SaveChangesAsync();

        db.Context.Players.Remove(db.Context.Players.First(p => p.Id == "player"));
        await db.Context.SaveChangesAsync();

        // there is no version of "the player is gone but the login still works" that anybody wants
        using var fresh = db.NewContext();
        fresh.PlayerSessions.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1, false, true)]    // an hour left, not revoked
    [InlineData(-1, false, false)]  // expired an hour ago
    [InlineData(1, true, false)]    // still in date, but signed out
    [InlineData(-1, true, false)]   // both
    public void TestASessionIsUsableUntilItExpiresOrIsRevoked(
        int hoursUntilExpiry, bool revoked, bool usable)
    {
        var now = DateTimeOffset.UtcNow;

        var session = NewSession("player", "token");
        session.ExpiresAt = now.AddHours(hoursUntilExpiry);
        session.RevokedAt = revoked ? now.AddMinutes(-5) : null;

        session.IsUsable(now).Should().Be(usable);
    }

    [Fact]
    public async Task TestSigningOutLeavesTheRowBehind()
    {
        using var db = new SqliteUserTestDatabase();
        db.Context.Players.Add(NewPlayer("player", "player@example.com"));
        db.Context.PlayerSessions.Add(NewSession("player", "phone"));
        await db.Context.SaveChangesAsync();

        db.Context.PlayerSessions.First().RevokedAt = DateTimeOffset.UtcNow;
        await db.Context.SaveChangesAsync();

        // a token offered after a sign-out is somebody using a device they signed out of, which is
        // ordinary. A token nobody was ever issued is not, and a store that deleted the row would
        // have to answer both with the same shrug.
        using var fresh = db.NewContext();
        var session = fresh.PlayerSessions.Single(s => s.TokenHash == "phone");
        session.RevokedAt.Should().NotBeNull();
        session.IsUsable(DateTimeOffset.UtcNow).Should().BeFalse();
    }

    #endregion
    #region Codes

    [Fact]
    public async Task TestAnAddressMayHaveSeveralCodesInFlight()
    {
        using var db = new SqliteUserTestDatabase();

        db.Context.LoginCodes.Add(NewCode("player@example.com"));
        db.Context.LoginCodes.Add(NewCode("player@example.com"));
        await db.Context.SaveChangesAsync();

        // not a constraint, because pressing Send code twice is a thing people do when the first
        // mail is slow. Clearing the older one is the service's job and it is a delete, not a
        // failed insert — a store that refused the second would make a slow mail an outage.
        using var fresh = db.NewContext();
        fresh.LoginCodes.Count(c => c.Email == "player@example.com").Should().Be(2);
    }

    [Fact]
    public async Task TestACodeCanBeStoredForAnAddressNoPlayerHas()
    {
        using var db = new SqliteUserTestDatabase();

        db.Context.LoginCodes.Add(NewCode("nobody@example.com"));
        await db.Context.SaveChangesAsync();

        // no foreign key, deliberately: a request from an address with no row must be answerable
        // exactly like one from an address with a row, or the endpoint says who is a member
        using var fresh = db.NewContext();
        fresh.LoginCodes.Should().ContainSingle(c => c.Email == "nobody@example.com");
    }

    [Theory]
    [InlineData(10, 0, false, true)]    // fresh
    [InlineData(-1, 0, false, false)]   // expired a minute ago
    [InlineData(10, 5, false, false)]   // worn down to the ceiling
    [InlineData(10, 0, true, false)]    // already used
    public void TestACodeIsOpenUntilItIsSpent(
        int minutesUntilExpiry, int attempts, bool consumed, bool open)
    {
        var now = DateTimeOffset.UtcNow;

        var code = NewCode("player@example.com");
        code.ExpiresAt = now.AddMinutes(minutesUntilExpiry);
        code.Attempts = attempts;
        code.ConsumedAt = consumed ? now.AddMinutes(-1) : null;

        code.IsOpen(now, maxAttempts: 5).Should().Be(open);
    }

    #endregion
    #region The upgrade

    [Fact]
    public async Task TestUpgradingAStoreThatHasBeenPlayedOnKeepsEverything()
    {
        using var db = new SqliteUserTestDatabase(targetMigration: "InitialUserSchema");

        // written the way the old schema knew how, because the model in this build has columns the
        // store does not have yet — which is the situation the Pi is in the moment this ships
        db.Context.Database.ExecuteSqlRaw(
            """
            INSERT INTO Player (Id, Name, SortOrder, CreatedAt)
            VALUES ('player', 'Player', 100, '2026-01-01 00:00:00.0000000+00:00');

            INSERT INTO PlayerResult
                (PlayerId, PuzzleId, ElapsedMs, HintsUsed, FirstSolvedAt, BestAt, Solves)
            VALUES ('player', 'abcdef0123456789', 61000, 2,
                    '2026-01-02 00:00:00.0000000+00:00',
                    '2026-01-03 00:00:00.0000000+00:00', 3);
            """);

        UserDatabase.Migrate(db.Context);

        // The record of solves is the one thing in this installation that no amount of computing
        // can reproduce. A migration that adds a column by rebuilding the table is a migration that
        // can drop it, so this asserts the rows rather than the schema.
        using var fresh = db.NewContext();

        var player = fresh.Players.Single();
        player.Id.Should().Be("player");
        player.Name.Should().Be("Player");
        player.SortOrder.Should().Be(100);

        // and arrives unclaimed, which is what the new columns mean for somebody who was already here
        player.Email.Should().BeNull();
        player.InvitedAt.Should().BeNull();
        player.IsAdmin.Should().BeFalse();

        var result = fresh.PlayerResults.Single();
        result.PlayerId.Should().Be("player");
        result.PuzzleId.Should().Be("abcdef0123456789");
        result.ElapsedMs.Should().Be(61000);
        result.HintsUsed.Should().Be(2);
        result.Solves.Should().Be(3);

        // The column that said when the best solve was made now says when the last one was. Renamed
        // rather than dropped and added, so the date a solve happened is carried across with it.
        result.LastSolvedAt.Should().Be(DateTimeOffset.Parse("2026-01-03T00:00:00+00:00"));
        result.Checks.Should().Be(0, "nothing counted checks before this");

        // and the new tables are there and empty, rather than absent
        fresh.PlayerSessions.Should().BeEmpty();
        fresh.LoginCodes.Should().BeEmpty();
        fresh.SavedGames.Should().BeEmpty();
        fresh.Friendships.Should().BeEmpty();

        // the upgraded store can be signed in to, which is the whole point of running it
        fresh.PlayerSessions.Add(NewSession("player", "phone"));
        (await fresh.SaveChangesAsync()).Should().Be(1);
    }

    /// <summary>
    /// The second half of playing together arrived as a migration of its own, after stores already
    /// had the first: a game going when it lands is a game both players still have, with neither of
    /// them having left it.
    /// </summary>
    [Fact]
    public void TestAGameTogetherGoingWhenLeavingArrivesIsStillGoingAfterIt()
    {
        using var db = new SqliteUserTestDatabase(targetMigration: "CoopGames");

        db.Context.Database.ExecuteSqlRaw(
            """
            INSERT INTO Player (Id, Name, SortOrder, CreatedAt)
            VALUES ('player', 'Player', 100, '2026-01-01 00:00:00.0000000+00:00'),
                   ('friend', 'Friend', 200, '2026-01-01 00:00:00.0000000+00:00');

            INSERT INTO CoopGame
                (Id, PuzzleId, GeometryId, Givens, Solution, Name, HostId, GuestId, HostGrids,
                 GuestGrids, "Values", Marks, HostUndo, GuestUndo, HintKeys, CheckKeys, MarksFilled,
                 ElapsedMs, Version, CreatedAt, AcceptedAt, UpdatedAt)
            VALUES ('game', 'abcdef0123456789', 'composed-twin', '10', '12', 'Twins', 'player',
                    'friend', '[0]', '[1]', '12', '["",""]', '[]', '[]', '[]', '[]', 0, 61000, 7,
                    1767225600000, 1767225600000, 1767225600000);
            """);

        UserDatabase.Migrate(db.Context);

        using var fresh = db.NewContext();
        var game = fresh.CoopGames.Single();

        game.Values.Should().Be("12");
        game.ElapsedMs.Should().Be(61000);
        game.Version.Should().Be(7);
        game.HasLeft("player").Should().BeFalse();
        game.HasLeft("friend").Should().BeFalse();
    }

    #endregion
    #region Private and protected members

    private static Player NewPlayer(string id, string? email) => new()
    {
        Id = id,
        Name = id,
        Email = email,
        CreatedAt = DateTimeOffset.UtcNow
    };

    private static PlayerSession NewSession(string playerId, string tokenHash, string? label = null)
    {
        var now = DateTimeOffset.UtcNow;

        return new PlayerSession
        {
            PlayerId = playerId,
            TokenHash = tokenHash,
            Label = label,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now.AddYears(1)
        };
    }

    private static LoginCode NewCode(string email)
    {
        var now = DateTimeOffset.UtcNow;

        return new LoginCode
        {
            Email = email,
            CodeHash = Guid.NewGuid().ToString("N"),
            Salt = "c2FsdA==",
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(10)
        };
    }

    #endregion
}
