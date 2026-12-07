using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ECommerceAnalytics.Application.Accounts;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Accounts.Mail;

public sealed class ResendEmailTransport(HttpClient httpClient, IOptions<AccountMailOptions> options) : ITransactionalEmailTransport
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task SendAsync(Guid messageId, TransactionalEmail email, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ApiKey))
            throw new PermanentEmailDeliveryException("EmailApiKeyMissing");

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(o.ApiBaseUrl), "emails"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", messageId.ToString("N"));
        request.Content = JsonContent.Create(
            new ResendSendRequest(o.From, [email.Recipient], email.Subject, email.TextBody, email.HtmlBody),
            options: JsonOptions);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (response.IsSuccessStatusCode) return;

        var statusCode = (int)response.StatusCode;
        var errorCode = $"ResendHttp{statusCode}";
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.UnprocessableEntity)
            throw new PermanentEmailDeliveryException(errorCode);

        throw new HttpRequestException(errorCode, null, response.StatusCode);
    }

    private sealed record ResendSendRequest(string From, string[] To, string Subject, string Text, string? Html);
}
