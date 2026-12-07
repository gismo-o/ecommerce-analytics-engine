using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Accounts;

public sealed class AccountMailTests
{
    [Theory]
    [InlineData("person@example.com", true)]
    [InlineData("not-an-email", false)]
    [InlineData("Somebody <person@example.com>", false)]
    public void Email_input_is_a_plain_mailbox(string value, bool expected) => Assert.Equal(expected, AccountRecoveryService.ValidEmail(value));

    [Fact]
    public void Production_requires_secure_links_and_api_mail_transport()
    {
        var o = new AccountMailOptions { WorkerEnabled = false };
        Assert.True(AccountMailOptions.IsValid(o, true));
        Assert.False(AccountMailOptions.IsValid(o, false));

        o.WorkerEnabled = true;
        Assert.False(AccountMailOptions.IsValid(o, true)); // ApiKey missing

        o.LinkBaseUrl = "https://app.example.com";
        o.ApiBaseUrl = "https://api.resend.com";
        o.ApiKey = "re_test_1234567890";
        o.From = "Commerce Analytics <accounts@example.com>";
        Assert.True(AccountMailOptions.IsValid(o, false));

        o.LinkBaseUrl = "https://app.example.com/redirect"; Assert.False(AccountMailOptions.IsValid(o, false));
        o.LinkBaseUrl = "https://user:password@app.example.com"; Assert.False(AccountMailOptions.IsValid(o, false));
        o.LinkBaseUrl = "https://app.example.com";
        o.ApiBaseUrl = "http://api.resend.com"; Assert.False(AccountMailOptions.IsValid(o, false));
        o.ApiBaseUrl = "https://api.resend.com";
        o.From = "commerce@example.test"; Assert.False(AccountMailOptions.IsValid(o, false));
        o.From = "accounts@example.com";
        o.Provider = "Unknown"; Assert.False(AccountMailOptions.IsValid(o, false));
    }

    [Fact]
    public void Account_secret_is_in_fragment_and_not_query_or_untrusted_host_input()
    {
        var composer = new AccountEmailComposer(Options.Create(new AccountMailOptions { LinkBaseUrl = "https://app.example.com" }));
        var message = composer.Action("reset", "user-1", "person@example.com", "secret/+token=");
        var link = message.TextBody.Split('\n').Single(l => l.StartsWith("https://"));
        var uri = new Uri(link);
        Assert.Equal("app.example.com", uri.Host);
        Assert.Empty(uri.Query);
        Assert.StartsWith("#account/reset?userId=user-1&code=", uri.Fragment);
        Assert.DoesNotContain("secret/+token=", link);
        Assert.DoesNotContain("person@example.com", link);
        Assert.NotNull(message.HtmlBody);
        Assert.Contains(WebUtility.HtmlEncode(link), message.HtmlBody);
    }

    [Fact]
    public async Task Resend_transport_sends_bearer_idempotency_key_and_json_payload()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        var handler = new StubHandler(async (req, ct) =>
        {
            captured = req;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"email_123"}""", Encoding.UTF8, "application/json")
            };
        });
        using var client = new HttpClient(handler);
        var options = Options.Create(new AccountMailOptions
        {
            ApiBaseUrl = "https://api.resend.com",
            ApiKey = "re_live_supersecretkey",
            From = "Commerce Analytics <noreply@example.com>"
        });
        var transport = new ResendEmailTransport(client, options);
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");

        await transport.SendAsync(id, new TransactionalEmail("user@example.com", "Konu", "Düz metin", "<p>HTML</p>"), default);

        Assert.NotNull(captured);
        Assert.Equal(HttpMethod.Post, captured!.Method);
        Assert.Equal("https://api.resend.com/emails", captured.RequestUri!.ToString());
        Assert.Equal("Bearer", captured.Headers.Authorization?.Scheme);
        Assert.Equal("re_live_supersecretkey", captured.Headers.Authorization?.Parameter);
        Assert.Equal("11111111222233334444555555555555", captured.Headers.GetValues("Idempotency-Key").Single());
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("Commerce Analytics <noreply@example.com>", doc.RootElement.GetProperty("from").GetString());
        Assert.Equal("user@example.com", doc.RootElement.GetProperty("to")[0].GetString());
        Assert.Equal("Konu", doc.RootElement.GetProperty("subject").GetString());
        Assert.Equal("Düz metin", doc.RootElement.GetProperty("text").GetString());
        Assert.Equal("<p>HTML</p>", doc.RootElement.GetProperty("html").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "ResendHttp400")]
    [InlineData(HttpStatusCode.Unauthorized, "ResendHttp401")]
    [InlineData(HttpStatusCode.Forbidden, "ResendHttp403")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "ResendHttp422")]
    public async Task Resend_transport_maps_client_errors_to_permanent_failure_without_leaking_secrets(HttpStatusCode status, string expectedCode)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)));
        using var client = new HttpClient(handler);
        var options = Options.Create(new AccountMailOptions { ApiKey = "re_live_supersecretkey", From = "noreply@example.com" });
        var transport = new ResendEmailTransport(client, options);

        var ex = await Assert.ThrowsAsync<PermanentEmailDeliveryException>(() =>
            transport.SendAsync(Guid.NewGuid(), new TransactionalEmail("secret-user@example.com", "Konu", "Gövde"), default));

        Assert.Equal(expectedCode, ex.ErrorCode);
        Assert.DoesNotContain("re_live_supersecretkey", ex.Message);
        Assert.DoesNotContain("secret-user@example.com", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Resend_transport_throws_retryable_exception_for_transient_errors(HttpStatusCode status)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)));
        using var client = new HttpClient(handler);
        var options = Options.Create(new AccountMailOptions { ApiKey = "re_live_supersecretkey", From = "noreply@example.com" });
        var transport = new ResendEmailTransport(client, options);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            transport.SendAsync(Guid.NewGuid(), new TransactionalEmail("user@example.com", "Konu", "Gövde"), default));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
