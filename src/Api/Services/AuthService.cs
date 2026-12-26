using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// Signing in, staying signed in, and stopping.
/// <para>
/// The whole of authentication, in one class, because the rules only make sense together: what a
/// code costs to guess depends on how often one can be asked for, and what a stolen token is worth
/// depends on whether the row behind it can be revoked. Split across three services they would be
/// three sets of constants nobody could check against each other.
/// </para>
/// <para>
/// <b>Every answer is the same answer.</b> Asking for a code tells the caller nothing — not whether
/// the address exists, not whether it is invited, not whether it asked too recently — because an
/// endpoint that distinguishes those is a way to find out who plays here. The service returns the
/// truth as a <see cref="CodeRequest"/> so that the log and the tests can see it; the host discards
/// it. This is the one place in the application where a caller is deliberately not told what
/// happened.
/// </para>
/// <para>
/// <b>Nobody signs up.</b> A row is written by <see cref="AccountEditor"/> and verifying a code only
/// attaches a session to one that already exists, so the allowlist is a fact about the store rather
/// than a list kept somewhere beside it. This class reads <see cref="Player.Enabled"/> and never
/// writes it; that switch belongs to whoever administers the installation, not to signing in.
/// </para>
/// </summary>
public class AuthService(UserDbContext users, IMailSender mail, ILogger<AuthService> log)
{
    #region Fields

    /// <summary>How long a one-time code is good for. Long enough for a slow mail, short enough to be a nuisance to attack.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    /// <summary>How long a session lasts without being used. Pushed out again every time it is.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(365);

    /// <summary>
    /// Wrong guesses a code survives. The fifth wrong answer spends it, so a code cannot be worn
    /// down even by somebody who has the whole ten minutes.
    /// </summary>
    public const int MaxAttempts = 5;

    /// <summary>
    /// Codes one address may ask for in an hour.
    /// <para>
    /// <b>Load bearing.</b> Six digits is a million possibilities, which is only out of reach while
    /// an attacker cannot keep asking for fresh ones: without this, a patient script gets a code
    /// every few seconds and needs nothing else. Three is enough for somebody whose first mail was
    /// slow and whose second went to spam.
    /// </para>
    /// </summary>
    public const int MaxCodesPerHour = 3;

    /// <summary>Window the count above applies over.</summary>
    public static readonly TimeSpan CodeRequestWindow = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a spent code's row is kept. Long enough to outlast the window it is counted in, and
    /// then swept: the rate limit is a count of rows, so the rows have to survive being used.
    /// </summary>
    public static readonly TimeSpan CodeRetention = TimeSpan.FromHours(24);

    /// <summary>
    /// How stale a session's <c>LastSeenAt</c> is allowed to get before it is written again.
    /// <para>
    /// A day. Writing it on every request would mean a write for every read the app makes, on a Pi,
    /// for a fact whose only consumer is a person deciding which of four devices to sign out.
    /// </para>
    /// </summary>
    public static readonly TimeSpan LastSeenPrecision = TimeSpan.FromDays(1);

    #endregion
    #region Signing in

    /// <summary>
    /// Sends a one-time code, if there is anybody to send one to.
    /// <para>
    /// The caller is told nothing; see the note on the class. The returned value is for the log and
    /// for tests.
    /// </para>
    /// </summary>
    public async Task<CodeRequest> RequestCodeAsync(
        string? email, CancellationToken cancellationToken = default)
    {
        var issued = await IssueCodeAsync(email, limited: true, cancellationToken);

        if (issued.Code is null)
            return issued.Outcome;

        try
        {
            await mail.SendAsync(
                EmailAddresses.Normalise(email!), "Your MultiSudoku code",
                CodeMessage(issued.Code), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Loud here and silent to the caller, which is the whole point. See CodeRequest.NotSent.
            log.LogError(exception, "A one-time code could not be sent. Nobody can sign in until " +
                                    "this is fixed; 'multisudoku accounts code' is the way in that " +
                                    "does not involve a provider.");

            return CodeRequest.NotSent;
        }

        return CodeRequest.Sent;
    }

    /// <summary>
    /// Makes a code and returns it, without sending anything.
    /// <para>
    /// <b>This hands back a working credential.</b> It is deliberately not reachable over HTTP and
    /// must not become so: what makes it safe is that its only caller is the command line, and
    /// running that means already having a shell on the machine that holds the store.
    /// </para>
    /// <para>
    /// It exists because mail is on the critical path of being able to play at all, and a provider
    /// that stops accepting — an expired key, a blocked address, an IP allowlist that quietly turns
    /// itself on — is otherwise a locked door with nobody on the inside. This is the way in that
    /// involves no third party: make a code, read it out, let them type it.
    /// </para>
    /// </summary>
    /// <param name="limited">
    /// Whether the per-address limit applies. It does for a request off the public endpoint and does
    /// not for one made by hand — an administrator issuing a code is most likely doing it precisely
    /// because somebody has already spent their three asking for one that never arrived.
    /// </param>
    public async Task<IssuedCode> IssueCodeAsync(
        string? email, bool limited = false, CancellationToken cancellationToken = default)
    {
        if (!EmailAddresses.IsPlausible(email))
            return new IssuedCode(CodeRequest.NotAnAddress, null);

        string address = EmailAddresses.Normalise(email!);
        var now = DateTimeOffset.UtcNow;

        // old rows go first, so that the count below is over the window and not over all of history
        await SweepCodesAsync(now, cancellationToken);

        if (limited)
        {
            int recent = await users.LoginCodes
                .CountAsync(c => c.Email == address && c.CreatedAt > now - CodeRequestWindow, cancellationToken);

            if (recent >= MaxCodesPerHour)
            {
                log.LogWarning("Refused a code for {Email}: {Count} already in the last hour.", address, recent);
                return new IssuedCode(CodeRequest.TooMany, null);
            }
        }

        var player = await users.Players
            .FirstOrDefaultAsync(p => p.Email == address, cancellationToken);

        if (player is not { Enabled: true })
        {
            // Deliberately not an error, and deliberately logged: somebody typing an address nobody
            // invited is either a typo or somebody trying it on, and both are worth being able to
            // see. A disabled account reads the same as one that never existed, here and in the
            // answer, because telling them apart tells a stranger who used to play here.
            log.LogInformation("A code was asked for {Email}, who cannot sign in.", address);
            return new IssuedCode(CodeRequest.NotInvited, null);
        }

        // Any code already in flight for this address stops working. Expired rather than deleted so
        // that it still counts against the hour — a resend is a request, and a limit that a resend
        // cleared would be a limit anybody could clear.
        await users.LoginCodes
            .Where(c => c.Email == address && c.ConsumedAt == null && c.ExpiresAt > now)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.ExpiresAt, now), cancellationToken);

        string code = Secrets.NewCode();
        string salt = Secrets.NewSalt();

        users.LoginCodes.Add(new LoginCode
        {
            Email = address,
            CodeHash = Secrets.HashCode(salt, code),
            Salt = salt,
            CreatedAt = now,
            ExpiresAt = now + CodeLifetime
        });

        // Saved before anything is sent, so that a provider answering slowly cannot leave a code
        // that went out but was never stored. The other way round — stored and not sent — is
        // survivable, and is what CodeRequest.NotSent describes.
        await users.SaveChangesAsync(cancellationToken);

        return new IssuedCode(CodeRequest.Sent, code);
    }

    /// <summary>
    /// Takes the digits and hands back a session.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The code is wrong, spent, or expired — all three worded identically, because which of them
    /// it was is exactly what an attacker would like to know.
    /// </exception>
    public async Task<SessionDto> VerifyAsync(
        VerifyRequestDto request, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        string address = EmailAddresses.IsPlausible(request.Email)
            ? EmailAddresses.Normalise(request.Email)
            : "";

        var code = address.Length == 0
            ? null
            : await users.LoginCodes
                .Where(c => c.Email == address)
                .OrderByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

        if (code is null || !code.IsOpen(now, MaxAttempts))
            throw Refused(address);

        if (!Secrets.Same(code.CodeHash, Secrets.HashCode(code.Salt, (request.Code ?? "").Trim())))
        {
            // counted before the answer, so that a client which gives up on the response still paid
            // for the guess
            code.Attempts++;
            await users.SaveChangesAsync(cancellationToken);

            log.LogWarning("A wrong code was offered for {Email}; {Left} attempts left.",
                address, Math.Max(0, MaxAttempts - code.Attempts));

            throw Refused(address);
        }

        var player = await users.Players
            .FirstOrDefaultAsync(p => p.Email == address, cancellationToken);

        // They could have been disabled in the ten minutes the code was alive. Checked again here
        // because the check at request time is about whether to send, and this one is about whether
        // to let in.
        if (player is not { Enabled: true })
            throw Refused(address);

        code.ConsumedAt = now;

        string token = Secrets.NewToken();

        var session = new PlayerSession
        {
            PlayerId = player.Id,
            TokenHash = Secrets.HashToken(token),
            Label = Trimmed(request.Device, 128),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + SessionLifetime
        };

        users.PlayerSessions.Add(session);
        await users.SaveChangesAsync(cancellationToken);

        log.LogInformation("{Player} signed in on {Device}.", player.Id, session.Label ?? "an unnamed device");

        return new SessionDto(token, session.ExpiresAt, await DescribeAsync(player, cancellationToken));
    }

    #endregion
    #region Staying signed in

    /// <summary>
    /// Who this token is, or null when it is nobody: unknown, revoked or expired, told apart only
    /// in the log.
    /// <para>
    /// On the path of every authenticated request, so it is one indexed lookup by hash and, at most
    /// once a day per session, one small write to push the expiry out. That sliding expiry is what
    /// "the app should remember me" means: somebody who plays never signs in again, and a device in
    /// a drawer lets itself out after a year.
    /// </para>
    /// </summary>
    public async Task<PlayerSession?> ResolveAsync(
        string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        string hash = Secrets.HashToken(token);
        var now = DateTimeOffset.UtcNow;

        var session = await users.PlayerSessions
            .Include(s => s.Player)
            .FirstOrDefaultAsync(s => s.TokenHash == hash, cancellationToken);

        if (session is null)
        {
            // a token nobody was ever issued is not the same event as one somebody signed out of,
            // which is the reason a revoked session keeps its row
            log.LogWarning("A session token that was never issued was presented.");
            return null;
        }

        if (!session.IsUsable(now))
            return null;

        // Disabling revokes every session it can see, so this is the race rather than the rule: a
        // request already in flight when somebody was disabled, or a row revoked by something that
        // did not go through AccountEditor. Cheap, and the alternative is an account that is only
        // disabled for the requests that happen to arrive late enough.
        if (session.Player is not { Enabled: true })
        {
            log.LogWarning("A session for the disabled account {Player} was presented.", session.PlayerId);
            return null;
        }

        if (now - session.LastSeenAt < LastSeenPrecision)
            return session;

        session.LastSeenAt = now;
        session.ExpiresAt = now + SessionLifetime;
        await users.SaveChangesAsync(cancellationToken);

        return session;
    }

    /// <summary>
    /// The administrator that address belongs to, or null when it belongs to nobody, to somebody
    /// who is not one, or to somebody who has been disabled.
    /// <para>
    /// The host half of the admin gate. Cloudflare says which address got through it, and this says
    /// whether that address is anybody here — because an Access policy is a list of people allowed
    /// to knock, and being on it is not the same as being an administrator of this installation.
    /// Which is the whole point of checking both: revoking somebody is one column here, and does not
    /// wait on a Zero Trust dashboard being edited correctly.
    /// </para>
    /// </summary>
    public async Task<Player?> FindAdministratorAsync(
        string email, CancellationToken cancellationToken = default)
    {
        string normalised = EmailAddresses.Normalise(email);

        if (normalised.Length == 0)
            return null;

        var player = await users.Players
            .FirstOrDefaultAsync(p => p.Email == normalised, cancellationToken);

        if (player is { IsAdmin: true, Enabled: true })
            return player;

        log.LogWarning("An Access assertion for {Email} is not an enabled administrator here.", normalised);

        return null;
    }

    /// <summary>Signs this device out. Does nothing when the token is already nobody.</summary>
    public async Task SignOutAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        string hash = Secrets.HashToken(token);

        // In a local rather than written into the lambda: EF reads DateTimeOffset.UtcNow there as
        // something to ask the database for, and there is no SQLite function that answers it.
        DateTimeOffset? now = DateTimeOffset.UtcNow;

        await users.PlayerSessions
            .Where(s => s.TokenHash == hash && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
    }

    /// <summary>
    /// Where this player is signed in, newest first, with the device asking marked.
    /// </summary>
    public async Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(
        string playerId, int currentSessionId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var sessions = await users.PlayerSessions
            .Where(s => s.PlayerId == playerId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(cancellationToken);

        return
        [
            .. sessions.Select(s => new DeviceDto(
                s.Id, s.Label, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, s.Id == currentSessionId))
        ];
    }

    /// <summary>
    /// Signs one of this player's devices out.
    /// <para>
    /// Scoped by player as well as by id, which is what makes the id safe to be a small number in a
    /// url: naming somebody else's session finds nothing rather than revoking it.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">This player has no such session.</exception>
    public async Task RevokeAsync(
        string playerId, int sessionId, CancellationToken cancellationToken = default)
    {
        DateTimeOffset? now = DateTimeOffset.UtcNow;

        int revoked = await users.PlayerSessions
            .Where(s => s.Id == sessionId && s.PlayerId == playerId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);

        if (revoked == 0)
            throw new KeyNotFoundException($"Player '{playerId}' has no session {sessionId}.");
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The one answer a failed verification ever gives. Wrong digits, a spent code, an expired one
    /// and a withdrawn invitation all read the same, because which it was is what somebody working
    /// through addresses would most like to learn.
    /// </summary>
    private ArgumentException Refused(string address)
    {
        log.LogWarning("A sign-in for {Email} was refused.", address.Length == 0 ? "an unusable address" : address);

        return new ArgumentException("That code is not right, or it has expired. Ask for another.");
    }

    private static string CodeMessage(string code) =>
        $"""
         Your code is {code}

         Type it into MultiSudoku to sign in. It is good for {CodeLifetime.TotalMinutes:0} minutes and
         can only be used once.

         If you did not ask for this, somebody typed your address by mistake. Nothing has happened to
         your account and you do not need to do anything.
         """;

    /// <summary>Removes codes older than they are ever counted or accepted.</summary>
    private Task SweepCodesAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        users.LoginCodes
            .Where(c => c.CreatedAt < now - CodeRetention)
            .ExecuteDeleteAsync(cancellationToken);

    private static string? Trimmed(string? value, int max)
    {
        string trimmed = (value ?? "").Trim();

        return trimmed.Length == 0 ? null
            : trimmed.Length <= max ? trimmed
            : trimmed[..max];
    }

    private async Task<PlayerDto> DescribeAsync(Player player, CancellationToken cancellationToken) =>
        new(player.Id,
            player.Name,
            await users.PlayerResults.CountAsync(r => r.PlayerId == player.Id, cancellationToken),
            player.CreatedAt);

    #endregion
}

/// <summary>
/// A code that was made, and what became of the request that asked for it.
/// <para>
/// <see cref="Code"/> is a working credential and is null for every outcome but
/// <see cref="CodeRequest.Sent"/>. It is declared here rather than in <c>Contracts</c> on purpose:
/// nothing in that folder is off the wire by accident, and this must never be on it.
/// </para>
/// </summary>
public record IssuedCode(CodeRequest Outcome, string? Code);
