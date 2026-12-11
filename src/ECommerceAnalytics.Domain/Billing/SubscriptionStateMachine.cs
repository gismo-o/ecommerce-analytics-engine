namespace ECommerceAnalytics.Domain.Billing;

public enum SubscriptionStatus
{
    Trialing,
    Active,
    PastDue,
    Cancelled
}

public enum SubscriptionTransitionDecision
{
    Apply,
    IgnoredOutOfOrder,
    IgnoredInvalidTransition
}

public sealed record SubscriptionTransitionResult(
    SubscriptionTransitionDecision Decision,
    SubscriptionStatus TargetStatus,
    string? Reason = null);

/// <summary>
/// Abonelik durum makinesi: sırasız (out-of-order) webhook olaylarını ve geçersiz durum geri dönüşlerini engeller.
/// </summary>
public static class SubscriptionStateMachine
{
    public static SubscriptionTransitionResult Evaluate(
        SubscriptionStatus? currentStatus,
        SubscriptionStatus incomingStatus,
        DateTimeOffset? lastEventOccurredAt,
        DateTimeOffset incomingOccurredAt,
        string? currentExternalSubscriptionId,
        string? incomingExternalSubscriptionId)
    {
        // İlk abonelik kaydı: her zaman kabul edilir.
        if (currentStatus is null)
            return new SubscriptionTransitionResult(SubscriptionTransitionDecision.Apply, incomingStatus);

        // Zaman damgası daha eski bir webhook geldiyse sırasızdır; mevcut yeni durumu ezmemelidir.
        if (lastEventOccurredAt.HasValue && incomingOccurredAt < lastEventOccurredAt.Value)
        {
            return new SubscriptionTransitionResult(
                SubscriptionTransitionDecision.IgnoredOutOfOrder,
                currentStatus.Value,
                "Gelen bildirim mevcut son olaydan daha eski.");
        }

        // Aynı durumda plan/dönem güncellemesi (örn. subscription.updated ile period_end uzaması) geçerlidir.
        if (currentStatus.Value == incomingStatus)
            return new SubscriptionTransitionResult(SubscriptionTransitionDecision.Apply, incomingStatus);

        var isNewSubscription =
            !string.IsNullOrWhiteSpace(incomingExternalSubscriptionId) &&
            !string.IsNullOrWhiteSpace(currentExternalSubscriptionId) &&
            !string.Equals(currentExternalSubscriptionId, incomingExternalSubscriptionId, StringComparison.Ordinal);

        var allowed = (currentStatus.Value, incomingStatus) switch
        {
            (SubscriptionStatus.Trialing, SubscriptionStatus.Active) => true,
            (SubscriptionStatus.Trialing, SubscriptionStatus.PastDue) => true,
            (SubscriptionStatus.Trialing, SubscriptionStatus.Cancelled) => true,

            (SubscriptionStatus.Active, SubscriptionStatus.PastDue) => true,
            (SubscriptionStatus.Active, SubscriptionStatus.Cancelled) => true,

            (SubscriptionStatus.PastDue, SubscriptionStatus.Active) => true,
            (SubscriptionStatus.PastDue, SubscriptionStatus.Cancelled) => true,

            // İptal edilmiş bir abonelik yalnızca yeni bir abonelik kimliği veya daha yeni aktivasyon olayıyla tekrar aktif olabilir.
            (SubscriptionStatus.Cancelled, SubscriptionStatus.Active) =>
                isNewSubscription || (lastEventOccurredAt.HasValue && incomingOccurredAt > lastEventOccurredAt.Value),
            (SubscriptionStatus.Cancelled, SubscriptionStatus.Trialing) => isNewSubscription,

            _ => false
        };

        if (!allowed)
        {
            return new SubscriptionTransitionResult(
                SubscriptionTransitionDecision.IgnoredInvalidTransition,
                currentStatus.Value,
                $"Geçersiz abonelik geçişi: {ToDbValue(currentStatus.Value)} -> {ToDbValue(incomingStatus)}.");
        }

        return new SubscriptionTransitionResult(SubscriptionTransitionDecision.Apply, incomingStatus);
    }

    public static string ToDbValue(SubscriptionStatus status) => status switch
    {
        SubscriptionStatus.Trialing => "trialing",
        SubscriptionStatus.Active => "active",
        SubscriptionStatus.PastDue => "past_due",
        SubscriptionStatus.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static SubscriptionStatus Parse(string value) => value.Trim().ToLowerInvariant() switch
    {
        "trialing" => SubscriptionStatus.Trialing,
        "active" => SubscriptionStatus.Active,
        "past_due" => SubscriptionStatus.PastDue,
        "cancelled" or "canceled" or "paused" => SubscriptionStatus.Cancelled,
        _ => throw new ArgumentException($"Bilinmeyen abonelik durumu: '{value}'.", nameof(value))
    };
}
