using Microsoft.EntityFrameworkCore.Design;

namespace SudokuLib.Data;

/// <summary>
/// Lets <c>dotnet ef</c> build a <see cref="UserDbContext"/> without the project having a host to
/// ask. Two contexts in one project means every <c>dotnet ef</c> command needs
/// <c>--context UserDbContext</c> to say which of them it means.
/// </summary>
public class UserDbContextFactory : IDesignTimeDbContextFactory<UserDbContext>
{
    public UserDbContext CreateDbContext(string[] args) => UserDatabase.Open();
}
