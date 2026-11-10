using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using ECommerceAnalytics.Infrastructure.Accounts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores;

public static class AccountEndpoints
{
    public sealed record Credentials(string Email, string Password, string? InviteCode);
    public sealed record RefreshBody(string RefreshToken);
    public static void MapStoreAccounts(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        var group = app.MapGroup("/api/account").RequireCors("StoreClient");
        group.MapGet("/csrf", (HttpContext c, IAntiforgery csrf) => Results.Ok(new { token = csrf.GetAndStoreTokens(c).RequestToken })).RequireRateLimiting("StoreRead");
        group.MapPost("/register", async (Credentials body, UserManager<StoreUser> users, IConfiguration config, IWebHostEnvironment env) =>
        {
            if (!Valid(body)) return Results.Problem(statusCode: 400, title: "Geçerli e-posta ve 12–128 karakterlik parola kullanın.");
            if (!env.IsDevelopment() && !env.IsEnvironment("Testing") && !EqualSecret(body.InviteCode, config["StoreAccounts:InviteCode"]))
                return Results.Problem(statusCode: 403, title: "Bu özel beta için davet kodu gerekiyor.");
            var email = body.Email.Trim();
            var result = await users.CreateAsync(new StoreUser { UserName = email, Email = email }, body.Password);
            return result.Succeeded ? Results.Ok() : Results.Problem(statusCode: 400, title: "Hesap oluşturulamadı. Bilgilerinizi kontrol edin veya giriş yapın.");
        }).RequireRateLimiting("StoreAuth");
        group.MapPost("/login", async (Credentials body, HttpRequest request, SignInManager<StoreUser> signIn) =>
        {
            if (!Valid(body)) return Results.Unauthorized();
            signIn.AuthenticationScheme = request.Query["useCookies"] == "true" ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;
            var result = await signIn.PasswordSignInAsync(body.Email.Trim(), body.Password, false, true);
            return result.Succeeded ? Results.Empty : Results.Problem(statusCode: 401, title: "Giriş yapılamadı. Bilgilerinizi kontrol edin; çok sayıda denemede 15 dakika bekleyin.");
        }).RequireRateLimiting("StoreAuth");
        group.MapPost("/refresh", async (RefreshBody body, IOptionsMonitor<BearerTokenOptions> options,
            SignInManager<StoreUser> signIn, RefreshTokenReplayStore replay, TimeProvider clock, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.RefreshToken) || body.RefreshToken.Length > 12_000) return Results.Unauthorized();
            var ticket = options.Get(IdentityConstants.BearerScheme).RefreshTokenProtector.Unprotect(body.RefreshToken);
            if (ticket?.Properties.ExpiresUtc is not { } expires || expires <= clock.GetUtcNow() ||
                await signIn.ValidateSecurityStampAsync(ticket.Principal) is not { } user) return Results.Unauthorized();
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
    }
    private static bool Valid(Credentials c) => c.Email is { Length: > 0 and <= 254 } && c.Password is { Length: >= 12 and <= 128 } &&
        MailAddress.TryCreate(c.Email.Trim(), out var m) && m.Address == c.Email.Trim();
    private static bool EqualSecret(string? a, string? b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
}
