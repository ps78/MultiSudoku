namespace SudokuLib.Data.Entities;

/// <summary>
/// One board two friends are solving together: a multi-grid puzzle split between them, each player
/// owning half of its grids.
/// <para>
/// <b>The board lives here, not in either player's browser.</b> Both are writing to it at once, so
/// there has to be one copy that is the board, and every move is applied to this row and handed on
/// to the other player from it. That is the difference in kind from a <see cref="SavedGame"/>, which
/// is a copy of one player's board written down after the fact.
/// </para>
/// <para>
/// <b>Who may change what is decided by the grids.</b> A cell may be changed by a player when any of
/// the grids it belongs to is theirs, so the blocks where a grid of each player's overlap are where
/// both can write, and everything else belongs to one of them. The split is drawn at random when the
/// game is made and never changes.
/// </para>
/// <para>
/// <b>Undo is per player.</b> Each keeps a stack of their own moves as the cells each one changed,
/// before and after; undoing restores a cell only while it still holds what that move left there, so
/// pressing Undo can never take back something the other player did.
/// </para>
/// <para>
/// <b>Leaving is one player's, not the game's.</b> A player who leaves is marked as having left
/// (<see cref="HostLeftAt"/>, <see cref="GuestLeftAt"/>) and the game goes on for the other; the
/// one who left can come back to it whenever they like, without being asked again, for as long as
/// the other is still in it. Only when both have left is the row deleted — there is then nobody
/// left for it to be a game of.
/// </para>
/// <para>
/// Gone once the puzzle is solved: both results are filed, with <c>Collaborative</c> set, in the same
/// write that deletes this row.
/// </para>
/// </summary>
public class CoopGame
{
    /// <summary>A short random id, which is what the game is addressed by in urls.</summary>
    public required string Id { get; set; }

    /// <summary>Which puzzle, by <c>Puzzle.PublicId</c> — the content hash, as every row in this file uses.</summary>
    public required string PuzzleId { get; set; }

    /// <summary>The shape the puzzle is laid out on, copied from the corpus when the game was made.</summary>
    public required string GeometryId { get; set; }

    /// <summary>The puzzle's clues, one character per cell, copied for the same reason.</summary>
    public required string Givens { get; set; }

    /// <summary>
    /// The puzzle's answer, worked out once when the game was made. Never sent anywhere: it is what
    /// the board is compared against when it fills, which is how this host knows the two of them have
    /// solved it without asking either of them.
    /// </summary>
    public required string Solution { get; set; }

    /// <summary>What the player app called the puzzle when the game was made.</summary>
    public string Name { get; set; } = "";

    /// <summary>Who asked.</summary>
    public required string HostId { get; set; }

    /// <summary>Who was asked.</summary>
    public required string GuestId { get; set; }

    /// <summary>The grids the host may write in, by grid id.</summary>
    public List<int> HostGrids { get; set; } = [];

    /// <summary>The grids the guest may write in, by grid id.</summary>
    public List<int> GuestGrids { get; set; } = [];

    /// <summary>The board's values, one character per cell in cell-id order, <c>0</c> for an empty cell.</summary>
    public required string Values { get; set; }

    /// <summary>The pencil marks, one entry per cell in cell-id order, the symbols marked there run together.</summary>
    public List<string> Marks { get; set; } = [];

    /// <summary>
    /// The host's undo stack, oldest first, as JSON: each step the cells one move changed, with what
    /// each held before and after it. Text for the same reason a saved game's history is.
    /// </summary>
    public string HostUndo { get; set; } = "[]";

    /// <summary>The guest's undo stack, the same shape as <see cref="HostUndo"/>.</summary>
    public string GuestUndo { get; set; } = "[]";

    /// <summary>The distinct hints either player has had, by identity. Both records carry them all.</summary>
    public List<string> HintKeys { get; set; } = [];

    /// <summary>The distinct boards either player has had checked.</summary>
    public List<string> CheckKeys { get; set; } = [];

    /// <summary>Whether either player had the app fill marks in.</summary>
    public bool MarksFilled { get; set; }

    /// <summary>
    /// The shared clock, as it stood at the last write. It runs while either player has the board in
    /// front of them, so it is the time the two of them spent on it rather than the time since it was
    /// made, and both records are filed with the same reading.
    /// </summary>
    public long ElapsedMs { get; set; }

    /// <summary>
    /// How many changes the board has been through. Every change carries the number it made, which is
    /// how a player who missed one knows to ask for the board again rather than drawing a wrong one.
    /// </summary>
    public long Version { get; set; }

    /// <summary>When the host asked.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the guest said yes, or null while they have not.</summary>
    public DateTimeOffset? AcceptedAt { get; set; }

    /// <summary>When the host left, or null while they are in it — which includes having come back.</summary>
    public DateTimeOffset? HostLeftAt { get; set; }

    /// <summary>When the guest left — saying no to the invitation is leaving too — or null.</summary>
    public DateTimeOffset? GuestLeftAt { get; set; }

    /// <summary>When the board last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The one of the two who is not <paramref name="playerId"/>.</summary>
    public string Other(string playerId) => HostId == playerId ? GuestId : HostId;

    /// <summary>Whether <paramref name="playerId"/> is one of the two.</summary>
    public bool Involves(string playerId) => HostId == playerId || GuestId == playerId;

    /// <summary>Whether <paramref name="playerId"/> has left the game and not come back.</summary>
    public bool HasLeft(string playerId) =>
        playerId == HostId ? HostLeftAt is not null : playerId == GuestId && GuestLeftAt is not null;

    /// <summary>The grids <paramref name="playerId"/> may write in; empty for anybody else.</summary>
    public IReadOnlyList<int> GridsOf(string playerId) =>
        playerId == HostId ? HostGrids : playerId == GuestId ? GuestGrids : [];

    public override string ToString() => $"{Id}: {HostId} and {GuestId} on {PuzzleId}";
}
