using System.Diagnostics.Metrics;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace ECommerceAnalytics.Infrastructure.Accounts.Mail;

public sealed class EmailOutboxDispatcher(DatabaseConnectionFactory factory, IDataProtectionProvider protection,
    ITransactionalEmailTransport transport, ILogger<EmailOutboxDispatcher> logger)
{
    private static readonly Meter Meter = new("Commerce.AccountMail");
    private static readonly Counter<long> Delivered = Meter.CreateCounter<long>("account_email_delivery");
    public async Task<bool> DispatchOnceAsync(CancellationToken ct)
    {
        await using var c = await factory.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE accounts.email_outbox SET status='expired',protected_payload=NULL,lease_id=NULL,locked_until=NULL
              WHERE status='pending' AND expires_at<=now() AND (locked_until IS NULL OR locked_until<now());
            UPDATE accounts.email_outbox SET status='dead',protected_payload=NULL,lease_id=NULL,locked_until=NULL
              WHERE status='pending' AND attempts>=8 AND (locked_until IS NULL OR locked_until<now());
            DELETE FROM accounts.email_outbox WHERE status<>'pending' AND created_at<now()-interval '7 days';
            """, cancellationToken: ct));
        var leaseId = Guid.NewGuid();
        var message = await c.QuerySingleOrDefaultAsync<Claimed>(new CommandDefinition("""
            WITH candidate AS (
              SELECT id FROM accounts.email_outbox WHERE status='pending' AND available_at<=now()
                AND expires_at>now() AND attempts<8 AND (locked_until IS NULL OR locked_until<now())
              ORDER BY available_at,created_at FOR UPDATE SKIP LOCKED LIMIT 1
            )
            UPDATE accounts.email_outbox q SET lease_id=@leaseId,locked_until=now()+interval '2 minutes',attempts=attempts+1
              FROM candidate WHERE q.id=candidate.id
              RETURNING q.id,q.protected_payload AS Payload,q.attempts
            """, new { leaseId }, cancellationToken: ct));
        if (message is null) return false;
        try
        {
            var json = protection.CreateProtector("Commerce.AccountMail.v1").Unprotect(message.Payload);
            var email = JsonSerializer.Deserialize<TransactionalEmail>(json) ?? throw new InvalidOperationException("Invalid protected email.");
            await transport.SendAsync(message.Id, email, ct);
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE accounts.email_outbox SET status='sent',protected_payload=NULL,sent_at=clock_timestamp(),
                    lease_id=NULL,locked_until=NULL,last_error_code=NULL WHERE id=@Id AND lease_id=@leaseId
                """, new { message.Id, leaseId }, cancellationToken: ct));
            Delivered.Add(1, new KeyValuePair<string, object?>("outcome", "sent"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (PermanentEmailDeliveryException e)
        {
            var code = e.ErrorCode[..Math.Min(e.ErrorCode.Length, 80)];
            logger.LogWarning("Account email {MessageId} attempt {Attempt} failed permanently ({ErrorCode})", message.Id, message.Attempts, code);
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE accounts.email_outbox SET status='dead',protected_payload=NULL,
                    lease_id=NULL,locked_until=NULL,last_error_code=@code
                WHERE id=@Id AND lease_id=@leaseId
                """, new { message.Id, leaseId, code }, cancellationToken: ct));
            Delivered.Add(1, new KeyValuePair<string, object?>("outcome", "permanent_failure"));
        }
        catch (Exception e)
        {
            // Exception text can contain addresses/server data. Log only bounded type and message ID.
            var code = e.GetType().Name[..Math.Min(e.GetType().Name.Length, 80)];
            logger.LogWarning("Account email {MessageId} attempt {Attempt} failed ({ErrorCode})", message.Id, message.Attempts, code);
            var delay = TimeSpan.FromSeconds(Math.Min(300, 5 * Math.Pow(2, message.Attempts - 1)));
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE accounts.email_outbox SET status=CASE WHEN attempts>=8 THEN 'dead' ELSE 'pending' END,
                    protected_payload=CASE WHEN attempts>=8 THEN NULL ELSE protected_payload END,
                    available_at=now()+@delay,lease_id=NULL,locked_until=NULL,last_error_code=@code
                WHERE id=@Id AND lease_id=@leaseId
                """, new { message.Id, leaseId, delay, code }, cancellationToken: ct));
            Delivered.Add(1, new KeyValuePair<string, object?>("outcome", "retry_or_dead"));
        }
        return true;
    }
    private sealed record Claimed(Guid Id, string Payload, int Attempts);
}
