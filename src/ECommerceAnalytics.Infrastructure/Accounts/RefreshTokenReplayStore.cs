using System.Security.Cryptography;
using System.Text;
using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Accounts;

public sealed class RefreshTokenReplayStore(DatabaseConnectionFactory factory)
{
    public async Task<bool> RedeemAsync(string token, string userId, DateTimeOffset expiresAt, CancellationToken ct)
    {
        // Store only a digest; raw access/refresh tokens never enter SQL or application logs.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await using var c = await factory.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM accounts.used_refresh_tokens WHERE expires_at < now()", cancellationToken: ct));
        return await c.ExecuteAsync(new CommandDefinition("INSERT INTO accounts.used_refresh_tokens(hash,user_id,expires_at) VALUES(@hash,@userId,@expiresAt) ON CONFLICT DO NOTHING", new { hash, userId, expiresAt }, cancellationToken: ct)) == 1;
    }
}
