using Microsoft.Extensions.Logging;

namespace SudokuLib.Api.Services;

/// <summary>
/// How a one-time code leaves the machine.
/// <para>
/// An interface with two implementations rather than a call to a mail provider, for one reason that
/// matters more than tidiness: sign-in has to be testable and has to work on a development machine
/// without an account anywhere. <see cref="LoggingMailSender"/> is what makes the whole flow
/// exercisable before a key exists, and what keeps <c>run_player_local.ps1</c> something that runs.
/// </para>
/// </summary>
public interface IMailSender
{
    /// <summary>
    /// Sends one plain-text message, or throws if it cannot.
    /// <para>
    /// Throwing is right: a code that was never sent is a person waiting for a mail that will not
    /// come, and answering them as though it had been sent makes an outage look like a spam folder.
    /// </para>
    /// </summary>
    Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken = default);
}

/// <summary>
/// Writes the message to the log instead of sending it.
/// <para>
/// <b>This prints a working credential into the log.</b> That is the point on a development machine
/// — the code is read out of the console and typed into the app, and no account anywhere is needed
/// to work on sign-in — and it is precisely why it must never be what is running in the deployment.
/// The host picks a sender by configuration and says in the log which one it chose, so that an
/// installation quietly mailing nobody is visible on the first line rather than at the first
/// attempt to sign in.
/// </para>
/// </summary>
public class LoggingMailSender(ILogger<LoggingMailSender> log) : IMailSender
{
    public Task SendAsync(
        string to, string subject, string body, CancellationToken cancellationToken = default)
    {
        log.LogWarning(
            "No mail provider is configured, so nothing was sent. The message for {To} was:\n" +
            "{Subject}\n{Body}", to, subject, body);

        return Task.CompletedTask;
    }
}
