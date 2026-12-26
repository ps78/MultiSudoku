using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Signing in.
/// <para>
/// The properties pinned here are the ones that make six digits safe — a code dies when it is used,
/// when it is guessed at too often, and when a newer one is asked for — and the one that makes the
/// endpoint safe to publish: that it says the same thing to everybody, so it cannot be used to find
/// out who plays here.
/// </para>
/// <para>
/// Every call gets its own service over its own context, the way a request does in the host. Sharing
/// one would let a change tracker answer a question the database should have, which is exactly the
/// kind of green test that goes red in production.
/// </para>
/// </summary>
public class TestAuthService : IDisposable
{
    #region Fields

    private const string _address = "player@example.com";

    private readonly string _userPath;
    private readonly List<UserDbContext> _contexts = [];
    private readonly RecordingMailSender _mail = new();

    public TestAuthService() =>
        _userPath = Path.Combine(Path.GetTempPath(), $"multisudoku-auth-{Guid.NewGuid():N}.user.db");

    public void Dispose()
    {
        foreach (var context in _contexts)
            context.Dispose();

        PuzzleDatabase.ReleaseConnections(_userPath);

        foreach (string file in new[] { _userPath, _userPath + "-wal", _userPath + "-shm" })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not fail a test run
            }
        }
    }

    #endregion
    #region Asking for a code

    [Fact]
    public async Task TestAnAddressNobodyInvitedIsSentNothing()
    {
        var outcome = await Auth().RequestCodeAsync("stranger@example.com");

        outcome.Should().Be(CodeRequest.NotInvited);
        _mail.Sent.Should().BeEmpty();

        // and no row, so that an uninvited address cannot be used to fill the table either
        Users().LoginCodes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("player")]
    [InlineData("player@nowhere")]
    public async Task TestSomethingThatCouldNotBeAnAddressIsNotSentTo(string? typed)
    {
        (await Auth().RequestCodeAsync(typed)).Should().Be(CodeRequest.NotAnAddress);

        // the mail bill and the rate limit are not spent on a name with no @ in it
        _mail.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task TestAnInvitedAddressGetsACode()
    {
        await InviteAsync();

        (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.Sent);

        _mail.Sent.Should().ContainSingle();
        _mail.Sent[0].To.Should().Be(_address);
        CodeIn(_mail.Sent[0].Body).Should().MatchRegex(@"^\d{6}$");
    }

    [Fact]
    public async Task TestTheCodeIsNotStoredInTheClear()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);

        string code = CodeIn(_mail.Sent[0].Body);
        var stored = Users().LoginCodes.Single();

        // a stolen store must not be a set of working codes
        stored.CodeHash.Should().NotContain(code);
        stored.CodeHash.Should().HaveLength(64);
        stored.Salt.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestHowAnAddressIsSpeltDoesNotMatter()
    {
        await InviteAsync("Player@Example.COM");

        // invited one way and asked for another: a login key that depended on the shift key would
        // be a second account somebody reaches by accident
        (await Auth().RequestCodeAsync("  player@example.com ")).Should().Be(CodeRequest.Sent);
    }

    [Fact]
    public async Task TestAskingAgainStopsTheFirstCodeWorking()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);
        string first = CodeIn(_mail.Sent[0].Body);

        await Auth().RequestCodeAsync(_address);
        string second = CodeIn(_mail.Sent[1].Body);

        // pressing Send code twice must not leave two working codes behind
        var offering = async () => await Auth().VerifyAsync(new VerifyRequestDto(_address, first));
        await offering.Should().ThrowAsync<ArgumentException>();

        (await Auth().VerifyAsync(new VerifyRequestDto(_address, second))).Token.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestAnAddressMayNotAskForeverOften()
    {
        await InviteAsync();

        for (int i = 0; i < AuthService.MaxCodesPerHour; i++)
            (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.Sent);

        // The limit is what makes six digits unguessable: without it a script asks for a fresh code
        // every few seconds and needs nothing cleverer than patience.
        (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.TooMany);
        _mail.Sent.Should().HaveCount(AuthService.MaxCodesPerHour);
    }

    [Fact]
    public async Task TestUsingACodeDoesNotClearTheLimit()
    {
        await InviteAsync();

        for (int i = 0; i < AuthService.MaxCodesPerHour; i++)
        {
            await Auth().RequestCodeAsync(_address);
            await Auth().VerifyAsync(new VerifyRequestDto(_address, CodeIn(_mail.Sent[^1].Body)));
        }

        // a spent code still counts against the hour, or signing in would be the way to reset the
        // limit that exists to stop somebody signing in
        (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.TooMany);
    }

    #endregion
    #region Offering it back

    [Fact]
    public async Task TestTheCodeSignsThePlayerIn()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);

        var session = await Auth().VerifyAsync(
            new VerifyRequestDto(_address, CodeIn(_mail.Sent[0].Body), "iPhone, Safari"));

        session.Token.Should().NotBeNullOrWhiteSpace();
        session.Player.Id.Should().Be("player");
        session.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow + AuthService.SessionLifetime, TimeSpan.FromMinutes(1));

        var stored = Users().PlayerSessions.Single();
        stored.Label.Should().Be("iPhone, Safari");
    }

    [Fact]
    public async Task TestTheTokenItselfIsNeverStored()
    {
        var session = await SignInAsync();

        var stored = Users().PlayerSessions.Single();

        // the store keeps a hash, which is why no response but the one that made it can ever hand
        // the token back
        stored.TokenHash.Should().NotBe(session.Token);
        stored.TokenHash.Should().HaveLength(64);
    }

    [Fact]
    public async Task TestACodeWorksOnlyOnce()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);
        string code = CodeIn(_mail.Sent[0].Body);

        await Auth().VerifyAsync(new VerifyRequestDto(_address, code));

        var again = async () => await Auth().VerifyAsync(new VerifyRequestDto(_address, code));
        await again.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestACodeCanBeGuessedAtOnlySoOften()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);
        string code = CodeIn(_mail.Sent[0].Body);

        for (int i = 0; i < AuthService.MaxAttempts; i++)
        {
            var wrong = async () => await Auth().VerifyAsync(new VerifyRequestDto(_address, Wrong(code)));
            await wrong.Should().ThrowAsync<ArgumentException>();
        }

        // the right digits no longer help: a code cannot be worn down by somebody with ten minutes
        var right = async () => await Auth().VerifyAsync(new VerifyRequestDto(_address, code));
        await right.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestAnExpiredCodeIsRefused()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);
        string code = CodeIn(_mail.Sent[0].Body);

        var aMinuteAgo = DateTimeOffset.UtcNow.AddMinutes(-1);

        await Users().LoginCodes.ExecuteUpdateAsync(c => c.SetProperty(x => x.ExpiresAt, aMinuteAgo));

        var offering = async () => await Auth().VerifyAsync(new VerifyRequestDto(_address, code));
        await offering.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestBeingDisabledWhileACodeWasInFlightStopsIt()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);
        string code = CodeIn(_mail.Sent[0].Body);

        await Accounts().UpdateAsync("player", new AccountUpdateDto(Enabled: false));

        // the check at request time decides whether to send; this one decides whether to let in, and
        // ten minutes is long enough for the answer to have changed
        var offering = async () => await Auth().VerifyAsync(new VerifyRequestDto(_address, code));
        await offering.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestADisabledAccountIsSentNothing()
    {
        await InviteAsync();
        await Accounts().UpdateAsync("player", new AccountUpdateDto(Enabled: false));

        // and reads exactly like an address nobody ever had, because telling the two apart tells a
        // stranger who used to play here
        (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.NotInvited);
        _mail.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task TestDisablingSignsEveryDeviceOut()
    {
        var phone = await SignInAsync(device: "iPhone, Safari");
        var laptop = await SignInAsync(invite: false, device: "Windows, Firefox");

        await Accounts().UpdateAsync("player", new AccountUpdateDto(Enabled: false));

        // within a request rather than within a year, which is the whole reason a session is a row
        (await Auth().ResolveAsync(phone.Token)).Should().BeNull();
        (await Auth().ResolveAsync(laptop.Token)).Should().BeNull();
    }

    [Fact]
    public async Task TestBeingLetBackInDoesNotResurrectOldSessions()
    {
        var session = await SignInAsync();

        await Accounts().UpdateAsync("player", new AccountUpdateDto(Enabled: false));
        await Accounts().UpdateAsync("player", new AccountUpdateDto(Enabled: true));

        // the sessions were the old permission, so there is nothing to restore: they sign in again
        (await Auth().ResolveAsync(session.Token)).Should().BeNull();
        (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.Sent);
    }

    [Fact]
    public async Task TestEveryRefusalReadsTheSame()
    {
        await InviteAsync();
        await Auth().RequestCodeAsync(_address);
        string code = CodeIn(_mail.Sent[0].Body);

        string wrongDigits = await MessageFrom(new VerifyRequestDto(_address, Wrong(code)));
        string unknownAddress = await MessageFrom(new VerifyRequestDto("nobody@example.com", "000000"));
        string notAnAddress = await MessageFrom(new VerifyRequestDto("nonsense", "000000"));

        // which of the three it was is exactly what somebody working through addresses would like to
        // learn, so the answer says none of it
        unknownAddress.Should().Be(wrongDigits);
        notAnAddress.Should().Be(wrongDigits);
    }

    #endregion
    #region Staying signed in

    [Fact]
    public async Task TestASessionResolvesToItsPlayer()
    {
        var session = await SignInAsync();

        var resolved = await Auth().ResolveAsync(session.Token);

        resolved.Should().NotBeNull();
        resolved!.PlayerId.Should().Be("player");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-token")]
    public async Task TestNobodyIsNobody(string token)
    {
        await SignInAsync();

        (await Auth().ResolveAsync(token)).Should().BeNull();
    }

    [Fact]
    public async Task TestSigningOutStopsTheToken()
    {
        var session = await SignInAsync();

        await Auth().SignOutAsync(session.Token);

        (await Auth().ResolveAsync(session.Token)).Should().BeNull();

        // the row stays, so a token that turns up afterwards is still distinguishable from one
        // nobody was ever issued
        Users().PlayerSessions.Single().RevokedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task TestUsingASessionPushesItsExpiryOut()
    {
        var session = await SignInAsync();

        // as though the app had not been opened for two days
        var twoDaysAgo = DateTimeOffset.UtcNow.AddDays(-2);
        var soon = DateTimeOffset.UtcNow.AddDays(200);

        await Users().PlayerSessions.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastSeenAt, twoDaysAgo)
            .SetProperty(x => x.ExpiresAt, soon));

        await Auth().ResolveAsync(session.Token);

        // "remember me" is this: somebody who plays never signs in again, and a device in a drawer
        // lets itself out after a year
        Users().PlayerSessions.Single().ExpiresAt
            .Should().BeCloseTo(DateTimeOffset.UtcNow + AuthService.SessionLifetime, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TestASessionUsedTodayIsNotWrittenAgain()
    {
        var session = await SignInAsync();
        var before = Users().PlayerSessions.Single().LastSeenAt;

        await Auth().ResolveAsync(session.Token);

        // a write for every read the app makes, on a Pi, for a fact whose only reader is somebody
        // choosing which of four devices to sign out
        Users().PlayerSessions.Single().LastSeenAt.Should().Be(before);
    }

    [Fact]
    public async Task TestAnExpiredSessionIsNobody()
    {
        var session = await SignInAsync();

        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);

        await Users().PlayerSessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, yesterday));

        (await Auth().ResolveAsync(session.Token)).Should().BeNull();
    }

    [Fact]
    public async Task TestSigningInTwiceLeavesTwoDevices()
    {
        await InviteAsync();

        var phone = await SignInAsync(invite: false, device: "iPhone, Safari");
        var laptop = await SignInAsync(invite: false, device: "Windows, Firefox");

        var current = await Auth().ResolveAsync(laptop.Token);
        var devices = await Auth().GetDevicesAsync("player", current!.Id);

        devices.Should().HaveCount(2);
        devices.Single(d => d.Current).Label.Should().Be("Windows, Firefox");

        // signing in on the laptop must not have signed the phone out
        (await Auth().ResolveAsync(phone.Token)).Should().NotBeNull();
    }

    [Fact]
    public async Task TestRevokingIsScopedToThePlayer()
    {
        await InviteAsync();
        var mine = await SignInAsync(invite: false);

        await InviteAsync("friend@example.com");
        var theirs = await SignInAsync("friend@example.com", invite: false);

        int theirSessionId = (await Auth().ResolveAsync(theirs.Token))!.Id;

        // a session id is a small number in a url, and this is what makes that safe: naming somebody
        // else's finds nothing rather than revoking it
        var revoking = async () => await Auth().RevokeAsync("player", theirSessionId);
        await revoking.Should().ThrowAsync<KeyNotFoundException>();

        (await Auth().ResolveAsync(theirs.Token)).Should().NotBeNull();
        (await Auth().ResolveAsync(mine.Token)).Should().NotBeNull();
    }

    #endregion
    #region When the provider will not take it

    /// <summary>
    /// A provider that refuses does not become an answer.
    /// <para>
    /// The failure that makes this matter is mundane — a key that expired, an address the account
    /// may not send from, an IP allowlist that turned itself on — and the shape of it is the danger:
    /// an exception here would surface as a 500 for an address that plays here and a 204 for one
    /// that does not, which is the membership oracle every other test in this file is about
    /// refusing. The outcome is reported, the caller is not.
    /// </para>
    /// </summary>
    [Fact]
    public async Task TestAProviderThatRefusesIsNotAnAnswer()
    {
        await InviteAsync();
        _mail.Refuses = true;

        var outcome = await Auth().RequestCodeAsync(_address);

        outcome.Should().Be(CodeRequest.NotSent);
        _mail.Sent.Should().BeEmpty();
    }

    /// <summary>
    /// And the code it made is still good. The row is written before anything is sent, so a refusal
    /// leaves something an administrator can read out — which is what stops a provider outage being
    /// a locked door.
    /// </summary>
    [Fact]
    public async Task TestACodeSurvivesTheProviderRefusingToSendIt()
    {
        await InviteAsync();
        _mail.Refuses = true;

        await Auth().RequestCodeAsync(_address);

        Users().LoginCodes.Should().ContainSingle();
    }

    [Fact]
    public async Task TestACodeCanBeMadeWithoutSendingAnything()
    {
        await InviteAsync();

        var issued = await Auth().IssueCodeAsync(_address);

        issued.Outcome.Should().Be(CodeRequest.Sent);
        issued.Code.Should().MatchRegex(@"^\d{6}$");
        _mail.Sent.Should().BeEmpty("nothing on that path sends");

        // and it is a real one: the point of making it by hand is that somebody can sign in with it
        var session = await Auth().VerifyAsync(new VerifyRequestDto(_address, issued.Code!));

        session.Token.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// The per-address limit does not apply to a code made by hand, and that is the case it exists
    /// for: somebody has spent all three asking for a code that was never going to arrive, and the
    /// way out must not be the thing the limit blocks.
    /// </summary>
    [Fact]
    public async Task TestACodeMadeByHandIsNotRateLimited()
    {
        await InviteAsync();

        for (int attempt = 0; attempt < AuthService.MaxCodesPerHour; attempt++)
            await Auth().RequestCodeAsync(_address);

        (await Auth().RequestCodeAsync(_address)).Should().Be(CodeRequest.TooMany);

        var issued = await Auth().IssueCodeAsync(_address);

        issued.Outcome.Should().Be(CodeRequest.Sent);
        issued.Code.Should().NotBeNull();
    }

    [Fact]
    public async Task TestNoCodeIsMadeByHandForSomebodyWhoCannotSignIn()
    {
        var issued = await Auth().IssueCodeAsync("stranger@example.com");

        issued.Outcome.Should().Be(CodeRequest.NotInvited);
        issued.Code.Should().BeNull();
    }

    #endregion
    #region Private and protected members

    /// <summary>A service over its own context, the way a request gets one.</summary>
    private AuthService Auth() => new(Users(), _mail, NullLogger<AuthService>.Instance);

    /// <summary>The other side of the same table: who is allowed in. See <see cref="TestAccountEditor"/>.</summary>
    private AccountEditor Accounts() => new(Users(), NullLogger<AccountEditor>.Instance);

    private UserDbContext Users()
    {
        var context = UserDatabase.Open(_userPath);

        if (_contexts.Count == 0)
            UserDatabase.Migrate(context);

        _contexts.Add(context);

        return context;
    }

    /// <summary>Adds an enabled account with a name taken from the address, so ids stay readable.</summary>
    private Task<AccountDto> InviteAsync(string email = _address) =>
        Accounts().CreateAsync(new AccountRequestDto(email.Split('@')[0], email));

    /// <summary>Invites, asks for a code and offers it back — the whole flow, for tests about what happens after it.</summary>
    private async Task<SessionDto> SignInAsync(
        string email = _address, bool invite = true, string? device = null)
    {
        if (invite)
            await InviteAsync(email);

        await Auth().RequestCodeAsync(email);

        return await Auth().VerifyAsync(
            new VerifyRequestDto(email, CodeIn(_mail.Sent[^1].Body), device));
    }

    private async Task<string> MessageFrom(VerifyRequestDto request)
    {
        try
        {
            await Auth().VerifyAsync(request);
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }

        throw new Xunit.Sdk.XunitException("That should not have been accepted.");
    }

    private static string CodeIn(string body) =>
        Regex.Match(body, @"\b\d{6}\b").Value;

    /// <summary>Six digits that are not these six.</summary>
    private static string Wrong(string code) =>
        code == "000000" ? "111111" : "000000";

    private sealed class RecordingMailSender : IMailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];

        /// <summary>Whether the provider is refusing, the way a blocked key or IP refuses.</summary>
        public bool Refuses { get; set; }

        public Task SendAsync(
            string to, string subject, string body, CancellationToken cancellationToken = default)
        {
            if (Refuses)
                throw new HttpRequestException("403 Forbidden: the IP address is not authorised.");

            Sent.Add((to, subject, body));
            return Task.CompletedTask;
        }
    }

    #endregion
}
