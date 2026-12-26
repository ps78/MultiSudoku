using System.Text.Json;

namespace SudokuLib.Data.Entities;

/// <summary>
/// A puzzle somebody photographed off paper and the server agreed was a puzzle: proper, not already
/// in the corpus, and kept here so that it can be played, saved, recorded and raced on like any
/// other.
/// <para>
/// <b>In the user store, not the corpus</b> — the same argument that put <see cref="PlayerResult"/>
/// here. The corpus is authored on the development machine and <i>replaced</i> on the Pi by
/// <c>./pi.sh push-db</c>; a scan is made where puzzles are played and cannot be made again, so a
/// scan kept in the corpus would be destroyed by the next push. See docs/ar-plan.md, "Keeping what
/// was scanned".
/// </para>
/// <para>
/// <b>One row per puzzle, not per scan.</b> The key is the content hash computed the way the corpus
/// computes one, so two people photographing the same newspaper get the same puzzle, the same id and
/// so one leaderboard. Who scanned it is <see cref="PlayerScan"/>, one row each; who scanned it
/// <i>first</i> is the credit, <see cref="FirstScannedBy"/>.
/// </para>
/// <para>
/// Only the clues. Whatever was written on the paper is a game, not the puzzle, and the picture never
/// leaves the device it was taken on.
/// </para>
/// </summary>
public class ScannedPuzzle
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>The puzzle's public id: the first 16 characters of its content hash.</summary>
    public required string PublicId { get; set; }

    /// <summary>The shape it is laid out on, e.g. <c>standard-9x9</c>.</summary>
    public required string GeometryId { get; set; }

    /// <summary>The clues, one character per cell in cell-id order, <c>0</c> for an empty cell.</summary>
    public required string Givens { get; set; }

    /// <summary>
    /// The one solution, found when the puzzle was kept — it had to be, since a puzzle with any other
    /// number of solutions is refused.
    /// </summary>
    public required string Solution { get; set; }

    /// <summary>
    /// What the engine measured of it, as a <see cref="Entities.Rating"/> written out as JSON, or null
    /// before the first measurement.
    /// <para>
    /// A document rather than the corpus's rating table: that table is keyed by a corpus row and
    /// lives in the other file, and nothing here is ever filtered by difficulty — a player's scans
    /// are a list of dozens, read whole. The rating keeps its own catalogue hash and metrics version,
    /// so a stale one is known on read and measured again; see <see cref="ReadRating"/>.
    /// </para>
    /// </summary>
    public string? Rating { get; set; }

    /// <summary>
    /// Who scanned it first — the credit, shown as "scanned by Anna". A player id with no foreign
    /// key: the puzzle belongs to everybody who has scanned it, and should not go with the first of
    /// them if that player is ever removed.
    /// </summary>
    public required string FirstScannedBy { get; set; }

    /// <summary>When it was first kept.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Everybody who has scanned it, the first scanner included.</summary>
    public List<PlayerScan> Scans { get; set; } = [];

    /// <summary>The stored measurement, or null when there is none.</summary>
    public Rating? ReadRating() =>
        Rating is { Length: > 0 } json ? JsonSerializer.Deserialize<Rating>(json, _json) : null;

    /// <summary>Keeps a measurement, replacing the one before.</summary>
    public void WriteRating(Rating rating) => Rating = JsonSerializer.Serialize(rating, _json);

    public override string ToString() => $"{PublicId} on {GeometryId}, scanned by {FirstScannedBy}";
}

/// <summary>
/// One player having scanned one puzzle: what puts it in their own <i>Scanned</i> list, and the name
/// they gave it there ("Zeit, Saturday"). The label is theirs, so two people who scanned the same
/// newspaper each call it what they like.
/// </summary>
public class PlayerScan
{
    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>The scanned puzzle's public id.</summary>
    public required string PuzzleId { get; set; }

    public ScannedPuzzle? Puzzle { get; set; }

    /// <summary>What this player calls it, or null when they have not named it.</summary>
    public string? Label { get; set; }

    /// <summary>When this player scanned it.</summary>
    public DateTimeOffset ScannedAt { get; set; }

    public override string ToString() => $"{PlayerId} scanned {PuzzleId}";
}
