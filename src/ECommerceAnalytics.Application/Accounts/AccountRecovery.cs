using System.Net.Mail;

namespace ECommerceAnalytics.Application.Accounts;

public sealed record RegisterAccount(string Email, string Password);
public sealed record ConsumeAccountLink(string UserId, string Code);
public sealed record ResetAccountPassword(string UserId, string Code, string NewPassword);
public sealed record TransactionalEmail(string Recipient, string Subject, string TextBody, string? HtmlBody = null);

public sealed class PermanentEmailDeliveryException(string errorCode) : Exception(errorCode)
{
    public string ErrorCode { get; } = errorCode;
}

public interface IAccountIdentityOperations
{
    Task RegisterAsync(RegisterAccount request, CancellationToken ct);
    Task RequestConfirmationAsync(string email, CancellationToken ct);
    Task RequestResetAsync(string email, CancellationToken ct);
    Task<bool> ConfirmAsync(ConsumeAccountLink request, CancellationToken ct);
    Task<bool> ResetAsync(ResetAccountPassword request, CancellationToken ct);
}
public interface ITransactionalEmailTransport
{
    Task SendAsync(Guid messageId, TransactionalEmail email, CancellationToken ct);
}
public sealed class AccountActionException(string message) : Exception(message);

// HTTP, Identity persistence and email API transport remain outside the application use cases.
public sealed class AccountRecoveryService(IAccountIdentityOperations identity)
{
    public static bool ValidEmail(string? email) => email is { Length: > 0 and <= 254 } &&
        MailAddress.TryCreate(email.Trim(), out var address) && address.Address == email.Trim();
    public static bool ValidPassword(string? password) => password is { Length: >= 12 and <= 128 };
    private static void Email(string? email)
    { if (!ValidEmail(email)) throw new AccountActionException("Geçerli bir e-posta adresi yazın."); }
    private static bool ValidLink(string? userId, string? code) => userId is { Length: > 0 and <= 256 } && code is { Length: > 0 and <= 8192 };
    public Task RegisterAsync(RegisterAccount request, CancellationToken ct)
    {
        Email(request.Email);
        if (!ValidPassword(request.Password)) throw new AccountActionException("Parola 12–128 karakter olmalıdır.");
        return identity.RegisterAsync(request with { Email = request.Email.Trim() }, ct);
    }
    public Task RequestConfirmationAsync(string email, CancellationToken ct)
    { Email(email); return identity.RequestConfirmationAsync(email.Trim(), ct); }
    public Task RequestResetAsync(string email, CancellationToken ct)
    { Email(email); return identity.RequestResetAsync(email.Trim(), ct); }
    public async Task ConfirmAsync(ConsumeAccountLink request, CancellationToken ct)
    {
        if (!ValidLink(request.UserId, request.Code) || !await identity.ConfirmAsync(request, ct)) throw InvalidLink();
    }
    public async Task ResetAsync(ResetAccountPassword request, CancellationToken ct)
    {
        if (!ValidPassword(request.NewPassword)) throw new AccountActionException("Parola 12–128 karakter olmalıdır.");
        if (!ValidLink(request.UserId, request.Code) || !await identity.ResetAsync(request, ct)) throw InvalidLink();
    }
    private static AccountActionException InvalidLink() => new("Bağlantı geçersiz, kullanılmış veya süresi dolmuş. Yeni bağlantı isteyin.");
}
