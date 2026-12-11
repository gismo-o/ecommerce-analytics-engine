namespace ECommerceAnalytics.Application.Billing;

public enum CheckoutIntentOutcome
{
    Created,
    Replayed,
    ConflictPayloadMismatch,
    ConflictInProgress,
    InvalidRequest,
    BillingDisabled
}

public sealed record PaymentIntentView(
    Guid Id,
    string PlanCode,
    long AmountMinor,
    string Currency,
    string Status,
    string Provider,
    string? CheckoutUrl,
    int Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

public sealed record CreateCheckoutIntentResult(
    CheckoutIntentOutcome Outcome,
    PaymentIntentView? Intent = null,
    string? Error = null);

public interface IPaymentIntentService
{
    Task<CreateCheckoutIntentResult> CreateOrReplayAsync(
        string ownerId,
        string idempotencyKey,
        string planCode,
        CancellationToken ct);

    Task<PaymentIntentView?> GetAsync(string ownerId, Guid intentId, CancellationToken ct);
}
