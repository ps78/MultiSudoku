using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace SudokuLib.Api.Services;

/// <summary>
/// What a sender needs to know to be able to send: the key, and who the mail is from.
/// </summary>
/// <param name="ApiKey">
/// The provider's key. Null or empty means no provider is configured, and the host falls back to
/// <see cref="LoggingMailSender"/>. It comes from configuration and never from the image.
/// </param>
/// <param name="FromAddress">
/// The address mail is sent as. It has to be on a domain whose DNS names the provider as allowed to
/// send for it, or the mail is accepted by the provider and dropped by the recipient — which looks
/// exactly like a code that never arrived.
/// </param>
public record MailOptions(string? ApiKey, string FromAddress, string FromName)
{
    /// <summary>Whether a real provider can be built from this.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(FromAddress);
}

/// <summary>
/// Sends through Brevo's transactional endpoint.
/// <para>
/// One POST with a key in a header, which is the whole reason a provider was chosen over SMTP on
/// the Pi: no credentials in a config file that also has to be a mail client, no connection to keep
/// alive, and deliverability handled by somebody whose business it is. A code in a spam folder is
/// an outage that looks like a bug in this application.
/// </para>
/// </summary>
public class BrevoMailSender(HttpClient client, MailOptions options, ILogger<BrevoMailSender> log)
    : IMailSender
{
    #region Fields

    private const string _endpoint = "https://api.brevo.com/v3/smtp/email";

    #endregion
    #region Public properties and methods

    public async Task SendAsync(
        string to, string subject, string body, CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = JsonContent.Create(new BrevoMessage(
                Sender: new BrevoAddress(options.FromAddress, options.FromName),
                To: [new BrevoAddress(to, null)],
                Subject: subject,
                TextContent: body))
        };

        // the key goes on the request rather than on the client, so that nothing else this client
        // is ever used for carries it by accident
        request.Headers.Add("api-key", options.ApiKey);

        var response = await client.SendAsync(request, cancellationToken);

        if (response.IsSuccessStatusCode)
            return;

        // The body carries the provider's reason — an unverified sender, a key that has been
        // rotated — and without it every failure reads as a status code. It cannot contain the
        // code: that is in the body we sent, not in the answer.
        string detail = await response.Content.ReadAsStringAsync(cancellationToken);

        log.LogError("Brevo refused a message to {To}: {Status} {Detail}", to, response.StatusCode, detail);

        throw new InvalidOperationException(
            $"The mail provider refused the message ({(int)response.StatusCode}).");
    }

    #endregion
    #region Private and protected members

    private record BrevoAddress(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("name")] string? Name);

    private record BrevoMessage(
        [property: JsonPropertyName("sender")] BrevoAddress Sender,
        [property: JsonPropertyName("to")] IReadOnlyList<BrevoAddress> To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("textContent")] string TextContent);

    #endregion
}
