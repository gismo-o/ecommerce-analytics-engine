using System.Text;
using Dapper;
using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Accounts;

public sealed class AccountIdentityOperations(AccountDbContext db, UserManager<StoreUser> users,
    AccountEmailComposer composer, IDataProtectionProvider protection) : IAccountIdentityOperations
{
    private readonly IDataProtector _payload = protection.CreateProtector("Commerce.AccountMail.v1");
    public async Task RegisterAsync(RegisterAccount request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = new StoreUser { UserName = request.Email, Email = request.Email };
        try
        {
            var result = await users.CreateAsync(user, request.Password);
            // Duplicate/otherwise rejected accounts deliberately share the accepted response.
            if (!result.Succeeded) return;
            var token = await users.GenerateEmailConfirmationTokenAsync(user);
            await QueueAsync(user, "confirm", composer.Action("confirm", user.Id, user.Email!, token), TimeSpan.FromHours(24), ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        { /* Concurrent duplicate registration rolls back with the same public response. */ }
    }
    public Task RequestConfirmationAsync(string email, CancellationToken ct) => RequestAsync(email, false, ct);
    public Task RequestResetAsync(string email, CancellationToken ct) => RequestAsync(email, true, ct);
    private async Task RequestAsync(string email, bool reset, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var found = await users.FindByEmailAsync(email);
        if (found is null) return;
        var user = await LockedUserAsync(found.Id, ct);
        if (user is null || user.NormalizedEmail != users.NormalizeEmail(email) || user.EmailConfirmed != reset) return;
        var kind = reset ? "reset" : "confirm";
        var allowed = await db.Database.GetDbConnection().ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT NOT EXISTS(SELECT 1 FROM accounts.email_outbox WHERE user_id=@id AND kind=@kind AND created_at>now()-interval '1 minute')
              AND (SELECT count(*) FROM accounts.email_outbox WHERE user_id=@id AND kind=@kind AND created_at>now()-interval '1 day') < 10
            """, new { id = user.Id, kind }, tx.GetDbTransaction(), cancellationToken: ct));
        if (!allowed) return;
        var token = reset ? await users.GeneratePasswordResetTokenAsync(user) : await users.GenerateEmailConfirmationTokenAsync(user);
        await QueueAsync(user, kind, composer.Action(kind, user.Id, user.Email!, token), reset ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(24), ct);
        await tx.CommitAsync(ct);
    }
    public async Task<bool> ConfirmAsync(ConsumeAccountLink request, CancellationToken ct)
    {
        var token = Decode(request.Code); if (token is null) return false;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await LockedUserAsync(request.UserId, ct);
        if (user is null || user.EmailConfirmed) return false;
        if (!(await users.ConfirmEmailAsync(user, token)).Succeeded) return false;
        // Confirmation also becomes single-use: invalidate the old token's stamp.
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) return false;
        await tx.CommitAsync(ct); return true;
    }
    public async Task<bool> ResetAsync(ResetAccountPassword request, CancellationToken ct)
    {
        var token = Decode(request.Code); if (token is null) return false;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await LockedUserAsync(request.UserId, ct);
        if (user is null || !user.EmailConfirmed) return false;
        if (!(await users.ResetPasswordAsync(user, token, request.NewPassword)).Succeeded) return false;
        if (!(await users.ResetAccessFailedCountAsync(user)).Succeeded || !(await users.SetLockoutEndDateAsync(user, null)).Succeeded) return false;
        await QueueAsync(user, "changed", composer.PasswordChanged(user.Email!), TimeSpan.FromDays(1), ct);
        await tx.CommitAsync(ct); return true;
    }
    private async Task<StoreUser?> LockedUserAsync(string id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT \"Id\" FROM accounts.\"AspNetUsers\" WHERE \"Id\"={id} FOR UPDATE", ct);
        var user = await users.FindByIdAsync(id);
        if (user is not null) await db.Entry(user).ReloadAsync(ct); // Refresh entities already tracked by authentication.
        return user;
    }
    private async Task QueueAsync(StoreUser user, string kind, TransactionalEmail email, TimeSpan validity, CancellationToken ct)
    {
        var encrypted = _payload.Protect(System.Text.Json.JsonSerializer.Serialize(email));
        await db.Database.GetDbConnection().ExecuteAsync(new CommandDefinition("""
            INSERT INTO accounts.email_outbox(id,user_id,kind,protected_payload,expires_at)
            VALUES(@id,@userId,@kind,@encrypted,clock_timestamp()+@validity)
            """, new { id = Guid.NewGuid(), userId = user.Id, kind, encrypted, validity },
            db.Database.CurrentTransaction!.GetDbTransaction(), cancellationToken: ct));
    }
    private static string? Decode(string code)
    {
        try { return new UTF8Encoding(false, true).GetString(WebEncoders.Base64UrlDecode(code)); }
        catch (Exception e) when (e is FormatException or DecoderFallbackException) { return null; }
    }
}
