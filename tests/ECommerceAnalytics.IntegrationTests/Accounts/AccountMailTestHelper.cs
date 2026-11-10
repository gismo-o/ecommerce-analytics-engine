using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace ECommerceAnalytics.IntegrationTests.Accounts;

internal static partial class AccountMailTestHelper
{
    public static async Task<(Guid Id, ConsumeAccountLink Link)> QueuedLinkAsync(WebApplicationFactory<Program> factory, string email, string kind)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var f = scope.ServiceProvider.GetRequiredService<DatabaseConnectionFactory>();
        await using var c = await f.OpenConnectionAsync();
        var row = await c.QuerySingleAsync<MailRow>("""
            SELECT q.id,q.protected_payload AS Payload FROM accounts.email_outbox q
            JOIN accounts."AspNetUsers" u ON u."Id"=q.user_id
            WHERE u."Email"=@email AND q.kind=@kind AND q.status='pending' ORDER BY q.created_at DESC LIMIT 1
            """, new { email, kind });
        Assert.DoesNotContain(email, row.Payload);
        var raw = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector("Commerce.AccountMail.v1").Unprotect(row.Payload);
        var message = JsonSerializer.Deserialize<TransactionalEmail>(raw)!;
        var uri = new Uri(LinkPattern().Match(message.TextBody).Value);
        Assert.Equal("localhost", uri.Host); Assert.Equal("", uri.Query);
        var query = QueryHelpers.ParseQuery(uri.Fragment[(uri.Fragment.IndexOf('?') + 1)..]);
        return (row.Id, new(query["userId"]!, query["code"]!));
    }
    public static async Task ConfirmQueuedAsync(WebApplicationFactory<Program> factory, HttpClient client, string email)
    {
        var (_, link) = await QueuedLinkAsync(factory, email, "confirm");
        (await client.PostAsJsonAsync("/api/account/confirm-email", link)).EnsureSuccessStatusCode();
    }
    [GeneratedRegex(@"https?://[^\s]+")]
    private static partial Regex LinkPattern();
    private sealed record MailRow(Guid Id, string Payload);
}
