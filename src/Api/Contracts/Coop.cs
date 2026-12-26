namespace SudokuLib.Api.Contracts;

/// <summary>
/// Asking a friend to solve a multi-grid puzzle together.
/// </summary>
/// <param name="PuzzleId">The puzzle's public id. Its shape has to have an even number of grids.</param>
/// <param name="FriendId">Who to ask. Has to be a friend — an accepted one.</param>
/// <param name="Name">What the app calls the puzzle, so both players' lists say the same thing.</param>
public record CoopInviteRequestDto(string PuzzleId, string FriendId, string? Name = null);

/// <summary>One of the two players, and the grids they may write in.</summary>
/// <param name="Grids">Grid ids, as the geometry numbers them.</param>
public record CoopPlayerDto(string Id, string Name, IReadOnlyList<int> Grids);

/// <summary>
/// One cell as it stands: what is entered in it and what is marked.
/// </summary>
/// <param name="Value">One character, <c>0</c> for an empty cell — the shape of a value string.</param>
/// <param name="Marks">The symbols marked there run together; empty for none.</param>
public record CoopCellDto(int Id, string Value, string Marks);

/// <summary>
/// Everything about a shared game that is not the board itself, sent with every change so that a
/// player who has it is never out of step about anything but the cells.
/// </summary>
/// <param name="Version">How many changes the board has been through. See <c>CoopGame.Version</c>.</param>
/// <param name="ElapsedMs">The shared clock, as of the moment this was sent.</param>
/// <param name="Running">Whether that clock is counting: somebody has the board in front of them.</param>
/// <param name="Present">Which of the two have it in front of them right now.</param>
/// <param name="HintKeys">The distinct hints either has had. Both records are filed with all of them.</param>
/// <param name="CheckKeys">The distinct boards either has had checked.</param>
/// <param name="MarksFilled">Whether either had the app fill marks in.</param>
/// <param name="HostUndo">How many of the host's own moves Undo can still take back.</param>
/// <param name="GuestUndo">The same, for the guest.</param>
/// <param name="Accepted">Whether the guest has said yes.</param>
/// <param name="Left">
/// Which of the two have left and not come back. The game goes on while one of them is still in
/// it, and whoever left can rejoin; it ends only when both have gone.
/// </param>
/// <param name="Results">
/// The two records, once the board has been filled in correctly — the host's first. Null until then.
/// </param>
public record CoopStatusDto(
    long Version,
    long ElapsedMs,
    bool Running,
    IReadOnlyList<string> Present,
    IReadOnlyList<string> HintKeys,
    IReadOnlyList<string> CheckKeys,
    bool MarksFilled,
    int HostUndo,
    int GuestUndo,
    bool Accepted,
    IReadOnlyList<string> Left,
    IReadOnlyList<PlayerResultDto>? Results = null);

/// <summary>
/// A shared game, whole: who is in it, who owns which grids, the board, and where it stands.
/// </summary>
/// <param name="Shape">
/// What the shape is called — "Twin 9x9" — which is what an invitation says it is to: the puzzle's
/// own name is often a date, and "solve Mon, Oct 5 together" does not say what is being asked.
/// </param>
/// <param name="Clues">The puzzle's clues, so a client can lay it out without asking the corpus.</param>
/// <param name="Values">The board's values, one character per cell.</param>
/// <param name="Marks">One entry per cell, the symbols marked there run together.</param>
public record CoopGameDto(
    string Id,
    string PuzzleId,
    string GeometryId,
    string Name,
    string Shape,
    string Clues,
    CoopPlayerDto Host,
    CoopPlayerDto Guest,
    string Values,
    IReadOnlyList<string> Marks,
    CoopStatusDto Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// A move: the cells it changes, as each should stand afterwards.
/// <para>
/// Cells rather than an intent ("place a 5 here"), so that the rules for what a placement does to the
/// marks around it — which are a player's own setting — stay in the one place that already has them,
/// the client's board, and this host only has to decide whether the player may touch those cells.
/// </para>
/// </summary>
public record CoopMoveRequestDto(IReadOnlyList<CoopCellDto> Cells);

/// <summary>
/// Help one of the two has had, to be added to what the game has had altogether. Any of the three;
/// the ones left out are not changed.
/// </summary>
/// <param name="HintKey">A hint's identity, as the client keys it.</param>
/// <param name="CheckKey">A checked board's identity, as the client keys it.</param>
/// <param name="MarksFilled">True when the app has filled marks in.</param>
public record CoopHelpRequestDto(string? HintKey = null, string? CheckKey = null, bool MarksFilled = false);

/// <summary>
/// Something that happened to a shared game, as the event stream and every write report it.
/// </summary>
/// <param name="Kind">
/// <c>snapshot</c> — the whole game, the first thing a stream sends; <c>change</c> — some cells
/// and the status; <c>status</c> — the status alone (somebody arrived, went away, left the game,
/// came back, or had some help); <c>ended</c> — the game is over without being solved, because
/// both of the two have left it.
/// </param>
/// <param name="By">Who made the change, or who ended it.</param>
/// <param name="Cells">For a change, the cells it changed, as they now stand.</param>
public record CoopEventDto(
    string Kind,
    CoopStatusDto? Status = null,
    CoopGameDto? Game = null,
    string? By = null,
    IReadOnlyList<CoopCellDto>? Cells = null);
