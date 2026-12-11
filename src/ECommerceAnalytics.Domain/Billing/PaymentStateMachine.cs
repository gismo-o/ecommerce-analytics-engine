namespace ECommerceAnalytics.Domain.Billing;

public enum PaymentIntentStatus
{
    Created,
    Pending,
    Processing,
    Succeeded,
    Failed,
    Cancelled,
    Expired
}

public sealed record PaymentTransitionResult(
    bool Allowed,
    PaymentIntentStatus From,
    PaymentIntentStatus To,
    string? Reason = null);

/// <summary>
/// Ödeme niyeti (PaymentIntent) için kesin durum makinesi.
/// Uç durumlara (succeeded, failed, cancelled, expired) ulaşan ödemeler geriye dönemez.
/// </summary>
public static class PaymentStateMachine
{
    public static bool IsTerminal(PaymentIntentStatus status) =>
        status is PaymentIntentStatus.Succeeded
            or PaymentIntentStatus.Failed
            or PaymentIntentStatus.Cancelled
            or PaymentIntentStatus.Expired;

    public static bool CanTransition(PaymentIntentStatus from, PaymentIntentStatus to) =>
        (from, to) switch
        {
            (PaymentIntentStatus.Created, PaymentIntentStatus.Pending) => true,
            (PaymentIntentStatus.Created, PaymentIntentStatus.Cancelled) => true,
            (PaymentIntentStatus.Created, PaymentIntentStatus.Expired) => true,

            (PaymentIntentStatus.Pending, PaymentIntentStatus.Processing) => true,
            (PaymentIntentStatus.Pending, PaymentIntentStatus.Succeeded) => true,
            (PaymentIntentStatus.Pending, PaymentIntentStatus.Failed) => true,
            (PaymentIntentStatus.Pending, PaymentIntentStatus.Cancelled) => true,
            (PaymentIntentStatus.Pending, PaymentIntentStatus.Expired) => true,

            (PaymentIntentStatus.Processing, PaymentIntentStatus.Succeeded) => true,
            (PaymentIntentStatus.Processing, PaymentIntentStatus.Failed) => true,

            _ => false
        };

    public static PaymentTransitionResult Evaluate(PaymentIntentStatus from, PaymentIntentStatus to)
    {
        if (from == to)
            return new PaymentTransitionResult(false, from, to, "Aynı duruma tekrar geçiş yok sayıldı.");

        if (IsTerminal(from))
            return new PaymentTransitionResult(false, from, to, $"Uç durumdan ({ToDbValue(from)}) geçiş yapılamaz.");

        if (!CanTransition(from, to))
            return new PaymentTransitionResult(false, from, to, $"Geçersiz ödeme durum geçişi: {ToDbValue(from)} -> {ToDbValue(to)}.");

        return new PaymentTransitionResult(true, from, to);
    }

    public static string ToDbValue(PaymentIntentStatus status) => status switch
    {
        PaymentIntentStatus.Created => "created",
        PaymentIntentStatus.Pending => "pending",
        PaymentIntentStatus.Processing => "processing",
        PaymentIntentStatus.Succeeded => "succeeded",
        PaymentIntentStatus.Failed => "failed",
        PaymentIntentStatus.Cancelled => "cancelled",
        PaymentIntentStatus.Expired => "expired",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static PaymentIntentStatus Parse(string value) => value.Trim().ToLowerInvariant() switch
    {
        "created" => PaymentIntentStatus.Created,
        "pending" => PaymentIntentStatus.Pending,
        "processing" => PaymentIntentStatus.Processing,
        "succeeded" => PaymentIntentStatus.Succeeded,
        "failed" => PaymentIntentStatus.Failed,
        "cancelled" or "canceled" => PaymentIntentStatus.Cancelled,
        "expired" => PaymentIntentStatus.Expired,
        _ => throw new ArgumentException($"Bilinmeyen ödeme durumu: '{value}'.", nameof(value))
    };
}
