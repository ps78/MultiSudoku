using Microsoft.Extensions.Logging.Abstractions;
using SudokuLib.Api.Services;

namespace SudokuLib.Cli;

/// <summary>
/// Asks the mail provider whether it will actually take a message, and says what it answered.
/// <para>
/// This exists because every way mail can be misconfigured produces the same symptom — a code that
/// never arrives — and they need completely different fixes. A wrong key is a 401. A sender address
/// the account has not verified is a 400 naming it. An IP allowlist that has turned itself on is a
/// 403. And SPF or DKIM that does not check out is none of those: the provider accepts the message,
/// answers 201, and the recipient's server drops it silently, which is the one failure this command
/// cannot see and the one worth reading the note below about.
/// </para>
/// <para>
/// Run inside the container, where the configuration actually is:
/// <c>./pi.sh cli mail-test you@example.com</c>
/// </para>
/// </summary>
public class MailCommands
{
    #region Public properties and methods

    public async Task Test(Args args)
    {
        string to = args.Positional.Count > 0
            ? args.Positional[0]
            : throw new ArgumentException("Send it to whom? Usage: multisudoku mail-test <address>");

        var options = Options(args);

        Console.WriteLine($"from      {Describe(options.FromAddress)}");
        Console.WriteLine($"api key   {(options.ApiKey is { Length: > 0 } key ? $"set, {key.Length} characters" : "(not set)")}");
        Console.WriteLine($"to        {to}");
        Console.WriteLine();

        if (!options.IsConfigured)
        {
            // The same fallback the host makes, and the same warning it prints on the way up.
            Console.WriteLine("No provider is configured, so nothing was sent and nothing would be.");
            Console.WriteLine("Set Mail__ApiKey and Mail__From. In the deployment those come from");
            Console.WriteLine("MULTISUDOKU_MAIL_KEY and MULTISUDOKU_MAIL_FROM in deploy/.env; see");
            Console.WriteLine("deploy/README.md.");
            return;
        }

        using var client = new HttpClient();
        var sender = new BrevoMailSender(client, options, NullLogger<BrevoMailSender>.Instance);

        try
        {
            await sender.SendAsync(to, "MultiSudoku test", Message);
        }
        catch (Exception exception)
        {
            Console.WriteLine("The provider refused it:");
            Console.WriteLine();
            Console.WriteLine($"  {exception.Message}");
            Console.WriteLine();
            Console.WriteLine("401 or 403 is the key or the IP allowlist; 400 usually names the sender");
            Console.WriteLine("address as one this account may not send from.");

            throw new InvalidOperationException("Mail is not working.");
        }

        Console.WriteLine("The provider accepted it.");
        Console.WriteLine();
        Console.WriteLine("That is not the same as it arriving. If it does not turn up, or turns up in");
        Console.WriteLine("a spam folder, the remaining suspects are SPF and DKIM on the sending");
        Console.WriteLine("domain — which this cannot check from here, because the rejection happens at");
        Console.WriteLine("the recipient long after the provider has said yes.");
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The same three settings the host reads, from the same place.
    /// <para>
    /// Read straight out of the environment rather than through configuration, because that is what
    /// the container has: compose sets <c>Mail__ApiKey</c> and friends, and a command that went
    /// looking in an appsettings file instead would report on something the host is not using.
    /// </para>
    /// </summary>
    private static MailOptions Options(Args args) => new(
        args.String("api-key") ?? Environment.GetEnvironmentVariable("Mail__ApiKey"),
        args.String("from") ?? Environment.GetEnvironmentVariable("Mail__From") ?? "",
        Environment.GetEnvironmentVariable("Mail__FromName") ?? "MultiSudoku");

    private static string Describe(string from) => from.Length > 0 ? from : "(not set)";

    private const string Message =
        """
        This is a test from MultiSudoku.

        If you are reading it, the provider accepted the message and your mail server did not
        throw it away, which is the whole of what needed proving.
        """;

    #endregion
}
