using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SudokuLib.Data;

/// <summary>
/// What an installation accumulates: who plays here, what they have solved, the games they are
/// part-way through and the boards they have put aside to come back to, who they count as friends,
/// the puzzles they have scanned off paper, the duels they have raced, and how they prove they are
/// themselves.
/// <para>
/// Sign-in belongs in this file rather than the other one for the same reason a solve does, only
/// more sharply: <c>./pi.sh push-db</c> replaces the corpus wholesale, and a session destroyed by a
/// re-rated corpus is not a session. Everybody would be signed out by an operation that has nothing
/// to do with them.
/// </para>
/// <para>
/// A second database rather than two more tables in the first, because the two halves have
/// opposite lifecycles. The corpus is authored on the development machine — imported, rated over
/// days, and shipped up as a file that <i>replaces</i> what is on the Pi. A player's record is made
/// where it is played and can never be recomputed. Putting both in one file meant that every push
/// of a re-rated corpus destroyed the only copy of the irreplaceable half; keeping them apart is
/// what makes <c>./pi.sh push-db</c> a safe thing to run.
/// </para>
/// <para>
/// Nothing here has a foreign key into the corpus and nothing there has one into this: rows point
/// across by <c>Puzzle.PublicId</c>, the content hash, which is the only puzzle key that means the
/// same thing in two files. See <see cref="PlayerResult.PuzzleId"/> for what that costs.
/// </para>
/// </summary>
public class UserDbContext(DbContextOptions<UserDbContext> options) : DbContext(options)
{
    #region Public properties and methods

    public DbSet<Player> Players => Set<Player>();

    public DbSet<PlayerResult> PlayerResults => Set<PlayerResult>();

    public DbSet<SolvedPuzzle> SolvedPuzzles => Set<SolvedPuzzle>();

    public DbSet<PlayerSession> PlayerSessions => Set<PlayerSession>();

    public DbSet<LoginCode> LoginCodes => Set<LoginCode>();

    public DbSet<RestorePoint> RestorePoints => Set<RestorePoint>();

    public DbSet<SavedGame> SavedGames => Set<SavedGame>();

    public DbSet<Friendship> Friendships => Set<Friendship>();

    public DbSet<CoopGame> CoopGames => Set<CoopGame>();

    public DbSet<Duel> Duels => Set<Duel>();

    public DbSet<ScannedPuzzle> ScannedPuzzles => Set<ScannedPuzzle>();

    public DbSet<PlayerScan> PlayerScans => Set<PlayerScan>();

    #endregion
    #region Private and protected members

    /// <summary>
    /// Stores an instant as milliseconds since the epoch rather than as text.
    /// <para>
    /// <b>SQLite cannot compare or order a <see cref="DateTimeOffset"/>.</b> EF writes one as text
    /// with its offset on the end, and two instants an hour apart in different offsets do not sort
    /// as what they are, so the provider refuses the query rather than answering it wrongly —
    /// <c>PlayerLibrary.GetResultsAsync</c> runs into the same wall and sorts in memory instead.
    /// </para>
    /// <para>
    /// In memory is the right answer there and the wrong one here. "How many codes has this address
    /// asked for in the last hour" is a rate limit, and a rate limit that reads every row it is
    /// counting is a way to attack the machine rather than a way to defend it. An integer compares,
    /// orders and indexes properly, which is what <c>(PlayerId, ExpiresAt)</c> and
    /// <c>(Email, CreatedAt)</c> are for.
    /// </para>
    /// <para>
    /// Applied only to the columns added for signing in. <see cref="Player.CreatedAt"/> and the
    /// dates on <see cref="PlayerResult"/> stay as they are: converting them would mean rewriting
    /// every row of the one table in this installation whose contents cannot be reproduced, to buy
    /// an ordering nothing asks the database for. The inconsistency is deliberate and this is the
    /// note that says so.
    /// </para>
    /// </summary>
    private static readonly ValueConverter<DateTimeOffset, long> _instant = new(
        value => value.ToUniversalTime().ToUnixTimeMilliseconds(),
        stored => DateTimeOffset.FromUnixTimeMilliseconds(stored));

    /// <summary>The same, for a column that may hold nothing. See <see cref="_instant"/>.</summary>
    private static readonly ValueConverter<DateTimeOffset?, long?> _instantOrNothing = new(
        value => value == null ? null : value.Value.ToUniversalTime().ToUnixTimeMilliseconds(),
        stored => stored == null ? null : DateTimeOffset.FromUnixTimeMilliseconds(stored.Value));

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Player>(entity =>
        {
            entity.ToTable("Player");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.Email).HasMaxLength(EmailAddresses.MaxLength);

            // The login key, and so the one thing here that must not be ambiguous. Unique rather
            // than merely indexed: the same mailbox reaching two rows is two sets of solves for one
            // person, and which one they land in would depend on which row a query happened to see
            // first. Several players may have no address at all — SQL does not treat two nulls as
            // equal, so this constrains the addresses without requiring one.
            entity.HasIndex(e => e.Email).IsUnique();

            entity.Property(e => e.InvitedAt).HasConversion(_instantOrNothing);

            // Enabled rather than Disabled, and defaulted true, so that every row this migration
            // finds — the seeded household, anybody already invited — comes out able to sign in.
            // A flag whose default locked everybody out would be a migration that took the
            // installation down.
            entity.Property(e => e.Enabled).HasDefaultValue(true);
        });

        model.Entity<PlayerResult>(entity =>
        {
            entity.ToTable("PlayerResult");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PlayerId).HasMaxLength(64);

            // The public id is the first 16 characters of the content hash. Sized to it rather than
            // left free so that a full hash written here by mistake is a failed insert.
            entity.Property(e => e.PuzzleId).HasMaxLength(16);

            // One result per player per puzzle. The pair is the real identity — the surrogate key
            // exists so the row can be referred to, not so the same pair can be stored twice — and
            // a unique index is what makes recording a solve an upsert rather than a race.
            entity.HasIndex(e => new { e.PlayerId, e.PuzzleId }).IsUnique();

            // the leaderboard for one puzzle, quickest first, and the listing's "which of these
            // have I done" both read this way round
            entity.HasIndex(e => new { e.PuzzleId, e.ElapsedMs });

            entity.HasOne(e => e.Player)
                  .WithMany(p => p.Results)
                  .HasForeignKey(e => e.PlayerId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SolvedPuzzle>(entity =>
        {
            entity.ToTable("SolvedPuzzle");

            // The content hash is the key. There is no surrogate because nothing refers to a row
            // here by anything else: it is looked up by the value a result already holds.
            entity.HasKey(e => e.PublicId);
            entity.Property(e => e.PublicId).HasMaxLength(16);
            entity.Property(e => e.GeometryId).HasMaxLength(64);
            entity.Property(e => e.Label).HasMaxLength(128);

            // A new column, so it gets the integer instant the sign-in columns use rather than the
            // text one the results carry. Nothing orders by it yet; storing an instant the database
            // can compare costs nothing here and is what PlayerResult's dates cannot be given
            // without rewriting the one table in this store that cannot be reproduced.
            entity.Property(e => e.SavedAt).HasConversion(_instant);
        });

        model.Entity<PlayerSession>(entity =>
        {
            entity.ToTable("PlayerSession");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PlayerId).HasMaxLength(64);

            // SHA-256 as lowercase hex. Sized to it so that a raw token written here by mistake is
            // a failed insert rather than a stored secret.
            entity.Property(e => e.TokenHash).HasMaxLength(64);
            entity.Property(e => e.Label).HasMaxLength(128);

            entity.Property(e => e.CreatedAt).HasConversion(_instant);
            entity.Property(e => e.LastSeenAt).HasConversion(_instant);
            entity.Property(e => e.ExpiresAt).HasConversion(_instant);
            entity.Property(e => e.RevokedAt).HasConversion(_instantOrNothing);

            // Every authenticated request looks a session up this way, so it is the index that has
            // to be right. Unique because the token is the identity: two rows sharing one would
            // make "who is this" a question with two answers.
            entity.HasIndex(e => e.TokenHash).IsUnique();

            // Listing somebody's devices, and sweeping up the expired ones.
            entity.HasIndex(e => new { e.PlayerId, e.ExpiresAt });

            // A deleted player takes their sessions with them. There is no version of "the player is
            // gone but the login still works" that anybody wants.
            entity.HasOne(e => e.Player)
                  .WithMany(p => p.Sessions)
                  .HasForeignKey(e => e.PlayerId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<LoginCode>(entity =>
        {
            entity.ToTable("LoginCode");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Email).HasMaxLength(EmailAddresses.MaxLength);
            entity.Property(e => e.CodeHash).HasMaxLength(64);
            entity.Property(e => e.Salt).HasMaxLength(32);

            entity.Property(e => e.CreatedAt).HasConversion(_instant);
            entity.Property(e => e.ExpiresAt).HasConversion(_instant);
            entity.Property(e => e.ConsumedAt).HasConversion(_instantOrNothing);

            // Not unique: a second request for the same address is allowed and clears the first,
            // which is a delete followed by an insert rather than a constraint. Ordered by age
            // because what is wanted is always the newest code for an address.
            entity.HasIndex(e => new { e.Email, e.CreatedAt });
        });

        model.Entity<RestorePoint>(entity =>
        {
            entity.ToTable("RestorePoint");

            // The pair is the identity and there is one row per pair, which is the whole of "a
            // single restore point per puzzle": saving again is an update, never a second row.
            entity.HasKey(e => new { e.PlayerId, e.PuzzleId });
            entity.Property(e => e.PlayerId).HasMaxLength(64);
            entity.Property(e => e.PuzzleId).HasMaxLength(16);

            // A list of strings, which EF stores as a JSON array in one text column. Nothing ever
            // queries inside it; the row is read and written whole.
            entity.Property(e => e.Marks);

            entity.Property(e => e.SavedAt).HasConversion(_instant);

            // A deleted player's boards go with them, the way their sessions do.
            entity.HasOne(e => e.Player)
                  .WithMany()
                  .HasForeignKey(e => e.PlayerId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SavedGame>(entity =>
        {
            entity.ToTable("SavedGame");

            // One game per player per puzzle, so saving again is an update and never a second row.
            entity.HasKey(e => new { e.PlayerId, e.PuzzleId });
            entity.Property(e => e.PlayerId).HasMaxLength(64);
            entity.Property(e => e.PuzzleId).HasMaxLength(16);
            entity.Property(e => e.GeometryId).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);

            // Lists of strings, stored as JSON arrays in one text column each, like a restore point's
            // marks. Read and written whole; nothing queries inside them.
            entity.Property(e => e.Marks);
            entity.Property(e => e.HintKeys);
            entity.Property(e => e.CheckKeys);

            entity.Property(e => e.StartedAt).HasConversion(_instant);
            entity.Property(e => e.SavedAt).HasConversion(_instant);

            entity.HasOne(e => e.Player)
                  .WithMany()
                  .HasForeignKey(e => e.PlayerId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Friendship>(entity =>
        {
            entity.ToTable("Friendship");

            // The unordered pair, stored in ordinal order, is the identity: one row whoever asked.
            entity.HasKey(e => new { e.PlayerA, e.PlayerB });
            entity.Property(e => e.PlayerA).HasMaxLength(64);
            entity.Property(e => e.PlayerB).HasMaxLength(64);
            entity.Property(e => e.RequestedBy).HasMaxLength(64);

            // The key's own index serves "every row with me as A"; this is the other half.
            entity.HasIndex(e => e.PlayerB);

            entity.Property(e => e.RequestedAt).HasConversion(_instant);
            entity.Property(e => e.AcceptedAt).HasConversion(_instantOrNothing);

            // Either player leaving takes the friendship with them. Two cascades onto one table is
            // something SQL Server refuses and SQLite does not; this store is SQLite.
            entity.HasOne<Player>()
                  .WithMany()
                  .HasForeignKey(e => e.PlayerA)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Player>()
                  .WithMany()
                  .HasForeignKey(e => e.PlayerB)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<CoopGame>(entity =>
        {
            entity.ToTable("CoopGame");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(32);
            entity.Property(e => e.PuzzleId).HasMaxLength(16);
            entity.Property(e => e.GeometryId).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.HostId).HasMaxLength(64);
            entity.Property(e => e.GuestId).HasMaxLength(64);

            // Lists stored as JSON arrays in one text column each, like a saved game's. Read and
            // written whole; nothing queries inside them.
            entity.Property(e => e.HostGrids);
            entity.Property(e => e.GuestGrids);
            entity.Property(e => e.Marks);
            entity.Property(e => e.HintKeys);
            entity.Property(e => e.CheckKeys);

            entity.Property(e => e.CreatedAt).HasConversion(_instant);
            entity.Property(e => e.AcceptedAt).HasConversion(_instantOrNothing);
            entity.Property(e => e.HostLeftAt).HasConversion(_instantOrNothing);
            entity.Property(e => e.GuestLeftAt).HasConversion(_instantOrNothing);
            entity.Property(e => e.UpdatedAt).HasConversion(_instant);

            // "The games I am in" is asked from both sides, so both columns are indexed.
            entity.HasIndex(e => e.HostId);
            entity.HasIndex(e => e.GuestId);

            // Either player's row going takes the game with it: unlike leaving the game, which they
            // can come back from, a player deleted from the installation never can.
            entity.HasOne<Player>()
                  .WithMany()
                  .HasForeignKey(e => e.HostId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Player>()
                  .WithMany()
                  .HasForeignKey(e => e.GuestId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Duel>(entity =>
        {
            entity.ToTable("Duel");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(32);
            entity.Property(e => e.PuzzleId).HasMaxLength(16);
            entity.Property(e => e.GeometryId).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.ChallengerId).HasMaxLength(64);
            entity.Property(e => e.OpponentId).HasMaxLength(64);
            entity.Property(e => e.Outcome).HasMaxLength(16);
            entity.Property(e => e.WinnerId).HasMaxLength(64);
            entity.Property(e => e.LeftBy).HasMaxLength(64);
            entity.Property(e => e.Note).HasMaxLength(256);

            entity.Property(e => e.CreatedAt).HasConversion(_instant);
            entity.Property(e => e.AcceptedAt).HasConversion(_instantOrNothing);
            entity.Property(e => e.StartsAt).HasConversion(_instantOrNothing);
            entity.Property(e => e.FinishedAt).HasConversion(_instantOrNothing);

            // "The duels I am in" is asked from both sides, so both columns are indexed.
            entity.HasIndex(e => e.ChallengerId);
            entity.HasIndex(e => e.OpponentId);

            // A player deleted from the installation takes their duels with them, points and all:
            // there is nobody left for the other's wins to have been against.
            entity.HasOne<Player>()
                  .WithMany()
                  .HasForeignKey(e => e.ChallengerId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Player>()
                  .WithMany()
                  .HasForeignKey(e => e.OpponentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ScannedPuzzle>(entity =>
        {
            entity.ToTable("ScannedPuzzle");

            // The content hash is the key, as it is for every puzzle this file knows: two people
            // scanning the same newspaper find the row the first of them made.
            entity.HasKey(e => e.PublicId);
            entity.Property(e => e.PublicId).HasMaxLength(16);
            entity.Property(e => e.GeometryId).HasMaxLength(64);
            entity.Property(e => e.FirstScannedBy).HasMaxLength(64);

            entity.Property(e => e.CreatedAt).HasConversion(_instant);

            // "How many has this player added today" is the daily cap, so it is asked of the
            // database and wants an index — and an instant it can compare.
            entity.HasIndex(e => new { e.FirstScannedBy, e.CreatedAt });
        });

        model.Entity<PlayerScan>(entity =>
        {
            entity.ToTable("PlayerScan");

            // One per player per puzzle: scanning the same page again is the same scan.
            entity.HasKey(e => new { e.PlayerId, e.PuzzleId });
            entity.Property(e => e.PlayerId).HasMaxLength(64);
            entity.Property(e => e.PuzzleId).HasMaxLength(16);
            entity.Property(e => e.Label).HasMaxLength(128);

            entity.Property(e => e.ScannedAt).HasConversion(_instant);

            // The key serves "my scans"; this is "who scanned this one".
            entity.HasIndex(e => e.PuzzleId);

            entity.HasOne(e => e.Player)
                  .WithMany()
                  .HasForeignKey(e => e.PlayerId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Puzzle)
                  .WithMany(p => p.Scans)
                  .HasForeignKey(e => e.PuzzleId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }

    #endregion
}
