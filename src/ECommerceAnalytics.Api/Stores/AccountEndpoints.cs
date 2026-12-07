using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using ECommerceAnalytics.Infrastructure.Accounts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using ECommerceAnalytics.Application.Accounts;
using System.Diagnostics;
using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Api.Stores;

public static class AccountEndpoints
{
    public sealed record Credentials(string Email, string Password, string? InviteCode);
    public sealed record RefreshBody(string RefreshToken);
    public sealed record EmailBody(string Email);
    public sealed record DeleteAccountBody(string Password);
    private static readonly object Accepted = new { message = "Uygun bir hesap varsa talebiniz alındı. E-postanızı kontrol edin." };
    public static void MapStoreAccounts(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        app.MapAccountBilling();
        var group = app.MapGroup("/api/account").RequireCors("StoreClient");
        group.MapGet("/csrf", (HttpContext c, IAntiforgery csrf) => Results.Ok(new { token = csrf.GetAndStoreTokens(c).RequestToken })).RequireRateLimiting("StoreRead");
        group.MapPost("/register", async (Credentials body, AccountRecoveryService accounts, IConfiguration config, IWebHostEnvironment env, CancellationToken ct) =>
        {
            if (!Valid(body)) return Results.Problem(statusCode: 400, title: "Geçerli e-posta ve 12–128 karakterlik parola kullanın.");
            var publicReg = config.GetValue("StoreAccounts:PublicRegistration", true);
            var configuredInvite = config["StoreAccounts:InviteCode"];
            if (!env.IsDevelopment() && !env.IsEnvironment("Testing") && (!publicReg || !string.IsNullOrWhiteSpace(configuredInvite)) && !EqualSecret(body.InviteCode, configuredInvite))
                return Results.Problem(statusCode: 403, title: "Bu kayıt akışı için geçerli bir davet kodu gerekiyor.");
            var started = Stopwatch.GetTimestamp();
            await accounts.RegisterAsync(new(body.Email, body.Password), ct);
            await MinimumResponseTime(started, ct);
            return Results.Json(Accepted, statusCode: 202);
        }).RequireRateLimiting("StoreAuth");
        group.MapPost("/resend-confirmation", async (EmailBody body, AccountRecoveryService accounts, CancellationToken ct) =>
        {
            var started = Stopwatch.GetTimestamp();
            await accounts.RequestConfirmationAsync(body.Email, ct);
            await MinimumResponseTime(started, ct);
            return Results.Json(Accepted, statusCode: 202);
        }).RequireRateLimiting("AccountRecovery");
        group.MapPost("/forgot-password", async (EmailBody body, AccountRecoveryService accounts, CancellationToken ct) =>
        {
            var started = Stopwatch.GetTimestamp();
            await accounts.RequestResetAsync(body.Email, ct);
            await MinimumResponseTime(started, ct);
            return Results.Json(Accepted, statusCode: 202);
        }).RequireRateLimiting("AccountRecovery");
        group.MapPost("/confirm-email", async (ConsumeAccountLink body, AccountRecoveryService accounts, CancellationToken ct) =>
        { await accounts.ConfirmAsync(body, ct); return Results.Ok(new { message = "E-postanız doğrulandı. Giriş yapabilirsiniz." }); }).RequireRateLimiting("StoreAuth");
        group.MapPost("/reset-password", async (ResetAccountPassword body, AccountRecoveryService accounts, CancellationToken ct) =>
        { await accounts.ResetAsync(body, ct); return Results.Ok(new { message = "Parolanız yenilendi. Yeni parolanızla giriş yapın." }); }).RequireRateLimiting("StoreAuth");
        group.MapPost("/login", async (Credentials body, HttpRequest request, SignInManager<StoreUser> signIn) =>
        {
            if (!Valid(body)) return Results.Unauthorized();
            signIn.AuthenticationScheme = request.Query["useCookies"] == "true" ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;
            var result = await signIn.PasswordSignInAsync(body.Email.Trim(), body.Password, false, true);
            return result.Succeeded ? Results.Empty : Results.Problem(statusCode: 401, title: "Giriş yapılamadı. Bilgilerinizi ve e-posta doğrulamanızı kontrol edin; çok sayıda denemede 15 dakika bekleyin.");
        }).RequireRateLimiting("StoreAuth");
        group.MapPost("/refresh", async (RefreshBody body, IOptionsMonitor<BearerTokenOptions> options,
            SignInManager<StoreUser> signIn, RefreshTokenReplayStore replay, TimeProvider clock, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.RefreshToken) || body.RefreshToken.Length > 12_000) return Results.Unauthorized();
            var ticket = options.Get(IdentityConstants.BearerScheme).RefreshTokenProtector.Unprotect(body.RefreshToken);
            if (ticket?.Properties.ExpiresUtc is not { } expires || expires <= clock.GetUtcNow() ||
                await signIn.ValidateSecurityStampAsync(ticket.Principal) is not { EmailConfirmed: true } user) return Results.Unauthorized();
            if (!await replay.RedeemAsync(body.RefreshToken, user.Id, expires, ct)) return Results.Unauthorized();
            return Results.SignIn(await signIn.CreateUserPrincipalAsync(user), authenticationScheme: IdentityConstants.BearerScheme);
        }).RequireRateLimiting("StoreAuth");
        group.MapGet("/me", async (HttpContext c, UserManager<StoreUser> users) =>
        {
            var u = await users.GetUserAsync(c.User);
            return u is null ? Results.Unauthorized() : Results.Ok(new { id = u.Id, email = u.Email });
        }).RequireAuthorization().RequireRateLimiting("StoreRead");
        group.MapPost("/logout", async (HttpContext c, UserManager<StoreUser> users, SignInManager<StoreUser> signIn) =>
        {
            var user = await users.GetUserAsync(c.User);
            if (user is null) return Results.Unauthorized();
            if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
                return Results.Problem(statusCode: 409, title: "Oturum sonlandırılamadı. Yeniden deneyin.");
            await signIn.SignOutAsync();
            return Results.Ok();
        }).RequireAuthorization().RequireRateLimiting("StoreRead");
        group.MapPost("/delete", async (DeleteAccountBody body, HttpContext c, UserManager<StoreUser> users,
            SignInManager<StoreUser> signIn, DatabaseConnectionFactory factory, CancellationToken ct) =>
        {
            var user = await users.GetUserAsync(c.User);
            if (user is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(body.Password) || !await users.CheckPasswordAsync(user, body.Password))
                return Results.Problem(statusCode: 400, title: "Mevcut parola doğrulanamadı. Hesap silinmedi.");

            await using (var conn = await factory.OpenConnectionAsync(ct))
            await using (var tx = await conn.BeginTransactionAsync(ct))
            {
                await conn.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId = user.Id }, tx, cancellationToken: ct));
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM commerce.stores WHERE owner_id = @ownerId;", new { ownerId = user.Id }, tx, cancellationToken: ct));
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM commerce.account_subscriptions WHERE owner_id = @ownerId;", new { ownerId = user.Id }, tx, cancellationToken: ct));
                await tx.CommitAsync(ct);
            }

            var deleted = await users.DeleteAsync(user);
            if (!deleted.Succeeded)
                return Results.Problem(statusCode: 500, title: "Hesap silinemedi. Lütfen tekrar deneyin.");

            await signIn.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting("StoreAuth");
    }
    private static async Task MinimumResponseTime(long started, CancellationToken ct)
    {
        var remaining = TimeSpan.FromMilliseconds(200) - Stopwatch.GetElapsedTime(started);
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining, ct);
    }
    private static bool Valid(Credentials c) => c.Email is { Length: > 0 and <= 254 } && c.Password is { Length: >= 12 and <= 128 } &&
        MailAddress.TryCreate(c.Email.Trim(), out var m) && m.Address == c.Email.Trim();
    private static bool EqualSecret(string? a, string? b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
}
