using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The two players the user-store tests are written about. An installation starts with none — a
/// player is made through Accounts or <c>multisudoku accounts</c> — so a test that needs somebody
/// to play adds them here.
/// </summary>
internal static class TestPlayers
{
    /// <summary>Adds a player and a friend, in that order, with no address.</summary>
    public static void Add(UserDbContext users)
    {
        users.Players.Add(new Player { Id = "player", Name = "Player", SortOrder = 100, CreatedAt = DateTimeOffset.UtcNow });
        users.Players.Add(new Player { Id = "friend", Name = "Friend", SortOrder = 200, CreatedAt = DateTimeOffset.UtcNow });
        users.SaveChanges();
    }
}
