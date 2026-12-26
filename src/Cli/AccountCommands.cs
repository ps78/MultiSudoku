using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SudokuLib.Api.Contracts;
using SudokuLib.Api.Services;
using SudokuLib.Data;

namespace SudokuLib.Cli;

/// <summary>
/// Who may sign in, and who may administer, from a shell on the machine that holds the store.
/// <para>
/// This exists because of a circle the API cannot break out of. Administering a published
/// installation needs a Cloudflare Access assertion <i>and</i> a player row with <c>IsAdmin</c>;
/// creating that row is itself an admin endpoint; so a deployment that has never had an
/// administrator has no way to acquire its first one. Nothing in the HTTP surface can be the answer
/// to that without being a hole in it.
/// </para>
/// <para>
/// The answer is that somebody with a shell on the Pi already has the database, and pretending
/// otherwise would buy nothing. So the bootstrap runs here, next to the file, reachable through
/// <c>./pi.sh cli accounts</c> over ssh — and it goes through <see cref="AccountEditor"/> rather than
/// writing rows itself, so the rules that matter are the same ones the account screen enforces: an
/// address is normalised and unique, disabling somebody signs their devices out, and the last
/// administrator cannot be demoted.
/// </para>
/// </summary>
public class AccountCommands
{
    #region Public properties and methods

    /// <summary>
    /// One verb with three actions, because they are one subject: <c>accounts</c>, <c>accounts add
    /// &lt;name&gt;</c>, <c>accounts set &lt;id&gt;</c>. Listing is the default, so that the verb
    /// typed on its own answers the question somebody arriving here actually has.
    /// </summary>
    public Task Run(Args args) => (args.Positional.Count == 0 ? "list" : args.Positional[0]) switch
    {
        "list" => List(args),
        "add" => Add(args),
        "set" => Set(args),
        "code" => Code(args),
        var other => throw new ArgumentException(
            $"Unknown action '{other}'. Usage: " +
            "multisudoku accounts [list | add <name> | set <id> | code <id-or-email>]")
    };

    /// <summary>Everybody the installation knows about.</summary>
    public async Task List(Args args)
    {
        using var users = Open(args, out string path);

        var accounts = await Editor(users).GetAccountsAsync();

        Console.WriteLine($"user store  {path}");
        Console.WriteLine();

        if (accounts.Count == 0)
        {
            Console.WriteLine("Nobody yet. 'multisudoku accounts add' is how the first one is made.");
            return;
        }

        Console.WriteLine($"{"ID",-18} {"NAME",-20} {"EMAIL",-30} {"ADMIN",-6} {"ENABLED",-8} {"SOLVED",6} DEVICES");

        foreach (var account in accounts)
            Console.WriteLine(
                $"{account.Id,-18} {account.Name,-20} {account.Email ?? "-",-30} " +
                $"{(account.IsAdmin ? "yes" : ""),-6} {(account.Enabled ? "yes" : "no"),-8} " +
                $"{account.Solved,6} {account.Devices,7}");

        if (!accounts.Any(account => account is { IsAdmin: true, Enabled: true, Email: { Length: > 0 } }))
            Console.WriteLine(
                "\nNobody here can administer this installation over HTTP: that needs an enabled " +
                "administrator with an address, matching the one Cloudflare Access lets through.");
    }

    /// <summary>
    /// Adds somebody. With <c>--email</c> they can sign in; without one they are a household player
    /// of the kind an installation starts with.
    /// </summary>
    public async Task Add(Args args)
    {
        using var users = Open(args, out _);

        string name = Subject(args)
            ?? throw new ArgumentException(
                "Who? Usage: multisudoku accounts add <name> [--email <address>] [--admin]");

        var account = await Editor(users).CreateAsync(
            new AccountRequestDto(name, args.String("email"), args.Flag("admin")));

        Console.WriteLine($"Added {account.Id} ({account.Name}).");
        Describe(account);
    }

    /// <summary>
    /// Changes somebody: their address, whether they administer, whether they may sign in at all.
    /// Only what is named is written.
    /// </summary>
    public async Task Set(Args args)
    {
        using var users = Open(args, out _);

        string id = Subject(args)
            ?? throw new ArgumentException(
                "Who? Usage: multisudoku accounts set <id> [--email <address>] [--admin|--no-admin] " +
                "[--enable|--disable] [--name <name>]");

        bool? admin = Tristate(args, "admin", "no-admin");
        bool? enabled = Tristate(args, "enable", "disable");

        if (args.String("email") is null && admin is null && enabled is null && args.String("name") is null)
            throw new ArgumentException("Nothing to change. Name at least one of --email, --name, " +
                                        "--admin/--no-admin, --enable/--disable.");

        var account = await Editor(users).UpdateAsync(
            id, new AccountUpdateDto(args.String("name"), args.String("email"), admin, enabled));

        Console.WriteLine($"Updated {account.Id}.");
        Describe(account);
    }

    /// <summary>
    /// Makes a one-time code and prints it, sending nothing.
    /// <para>
    /// The way in that involves no third party. Mail is on the critical path of being able to play
    /// at all — an expired key, a blocked sender, an IP allowlist that turned itself on while nobody
    /// was looking — and every one of those looks identical from the outside: a code that never
    /// arrives. This makes one and puts it on the terminal, to be read out.
    /// </para>
    /// <para>
    /// The per-address limit does not apply here, deliberately. Somebody who needs this has most
    /// likely already spent their three asking for a code that was never going to come.
    /// </para>
    /// </summary>
    public async Task Code(Args args)
    {
        using var users = Open(args, out _);

        string who = Subject(args)
            ?? throw new ArgumentException("Who? Usage: multisudoku accounts code <id-or-email>");

        // Either identifier, because whoever is doing this is reading one off a screen and should
        // not have to care which of the two columns they are looking at.
        var account = (await Editor(users).GetAccountsAsync())
            .FirstOrDefault(a =>
                string.Equals(a.Id, who, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Email, who, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Nobody here is '{who}'. 'multisudoku accounts' lists them.");

        if (account.Email is not { Length: > 0 })
            throw new InvalidOperationException(
                $"'{account.Id}' has no address, so there is nothing to sign in with. Give them one " +
                $"with: multisudoku accounts set {account.Id} --email <address>");

        var issued = await Auth(users).IssueCodeAsync(account.Email);

        if (issued.Code is null)
            throw new InvalidOperationException(
                $"No code was made for {account.Email}: {issued.Outcome}. A disabled account cannot " +
                "sign in; re-enable it with 'multisudoku accounts set --enable'.");

        Console.WriteLine($"Code for {account.Name} <{account.Email}>:  {issued.Code}");
        Console.WriteLine();
        Console.WriteLine($"Good for {AuthService.CodeLifetime.TotalMinutes:0} minutes, and once. It was");
        Console.WriteLine("not sent anywhere — read it out, and have them type it into the sign-in screen.");
    }

    #endregion
    #region Private and protected members

    /// <summary>Who the action is about: the token after the action itself.</summary>
    private static string? Subject(Args args) =>
        args.Positional.Count > 1 ? args.Positional[1] : null;

    /// <summary>
    /// The user store, migrated. Migrating here as the other verbs do: the file may not exist at
    /// all on a machine where the host has never run, and refusing to create it would make the
    /// bootstrap depend on having started the thing nobody can administer yet.
    /// </summary>
    private static UserDbContext Open(Args args, out string path)
    {
        path = DatabaseCommands.UserPath(args);

        var users = UserDatabase.Open(path);

        UserDatabase.Migrate(users);

        return users;
    }

    // The same service the account screen calls, with no logger: a command that prints what it did
    // has nowhere useful to send a second account of it.
    private static AccountEditor Editor(UserDbContext users) =>
        new(users, NullLogger<AccountEditor>.Instance);

    // The sender is never reached: the only thing asked of this is IssueCodeAsync, which makes a
    // code and sends nothing. Refusing rather than passing a working one is what keeps that true.
    private static AuthService Auth(UserDbContext users) =>
        new(users, new UnusedMailSender(), NullLogger<AuthService>.Instance);

    /// <summary>
    /// A pair of opposite flags as one nullable answer. Null means neither was given, which is what
    /// "leave it alone" has to look like when every field is optional.
    /// </summary>
    private static bool? Tristate(Args args, string on, string off)
    {
        bool yes = args.Flag(on);
        bool no = args.Flag(off);

        if (yes && no)
            throw new ArgumentException($"--{on} and --{off} cannot both be given.");

        return yes ? true : no ? false : null;
    }

    private static void Describe(AccountDto account)
    {
        Console.WriteLine($"  email    {account.Email ?? "(none — cannot sign in)"}");
        Console.WriteLine($"  admin    {(account.IsAdmin ? "yes" : "no")}");
        Console.WriteLine($"  enabled  {(account.Enabled ? "yes" : "no")}");

        if (account is { IsAdmin: true, Email: { Length: > 0 } })
            Console.WriteLine(
                "\nThis address must be the one the Cloudflare Access policy admits, or the admin " +
                "surface will still refuse it: the assertion says who got through, and this row " +
                "says who is an administrator here. Both have to agree.");
    }

    #endregion
}

/// <summary>
/// Stands in for a mail sender on a code path that must not send. Throwing rather than quietly doing
/// nothing, because a command whose whole purpose is "this went nowhere" would be a poor place to
/// discover that something did.
/// </summary>
internal class UnusedMailSender : IMailSender
{
    public Task SendAsync(
        string to, string subject, string body, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(
            "Nothing on this path sends mail. 'multisudoku accounts code' makes a code to read out.");
}
