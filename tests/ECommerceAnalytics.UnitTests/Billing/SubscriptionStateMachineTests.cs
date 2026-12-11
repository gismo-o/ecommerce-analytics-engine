using ECommerceAnalytics.Domain.Billing;

namespace ECommerceAnalytics.UnitTests.Billing;

public sealed class SubscriptionStateMachineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = T0.AddMinutes(5);
    private static readonly DateTimeOffset T2 = T0.AddMinutes(10);

    [Fact]
    public void First_event_is_always_applied()
    {
        var res = SubscriptionStateMachine.Evaluate(null, SubscriptionStatus.Active, null, T1, null, "sub_1");
        Assert.Equal(SubscriptionTransitionDecision.Apply, res.Decision);
        Assert.Equal(SubscriptionStatus.Active, res.TargetStatus);
    }

    [Fact]
    public void Older_out_of_order_webhook_cannot_overwrite_newer_cancellation()
    {
        // Önce T2'de iptal işlendi, ardından ağ gecikmesiyle T1'deki aktivasyon geldi.
        var res = SubscriptionStateMachine.Evaluate(
            currentStatus: SubscriptionStatus.Cancelled,
            incomingStatus: SubscriptionStatus.Active,
            lastEventOccurredAt: T2,
            incomingOccurredAt: T1,
            currentExternalSubscriptionId: "sub_1",
            incomingExternalSubscriptionId: "sub_1");

        Assert.Equal(SubscriptionTransitionDecision.IgnoredOutOfOrder, res.Decision);
        Assert.Equal(SubscriptionStatus.Cancelled, res.TargetStatus);
    }

    [Fact]
    public void PastDue_recovers_to_Active_on_newer_payment_event()
    {
        var res = SubscriptionStateMachine.Evaluate(
            currentStatus: SubscriptionStatus.PastDue,
            incomingStatus: SubscriptionStatus.Active,
            lastEventOccurredAt: T1,
            incomingOccurredAt: T2,
            currentExternalSubscriptionId: "sub_1",
            incomingExternalSubscriptionId: "sub_1");

        Assert.Equal(SubscriptionTransitionDecision.Apply, res.Decision);
        Assert.Equal(SubscriptionStatus.Active, res.TargetStatus);
    }

    [Fact]
    public void Cancelled_can_reactivate_only_with_new_subscription_or_newer_event()
    {
        // Aynı zaman damgası ve aynı subscription_id ile iptalden aktif'e dönülemez.
        var rejected = SubscriptionStateMachine.Evaluate(
            currentStatus: SubscriptionStatus.Cancelled,
            incomingStatus: SubscriptionStatus.Active,
            lastEventOccurredAt: T1,
            incomingOccurredAt: T1,
            currentExternalSubscriptionId: "sub_1",
            incomingExternalSubscriptionId: "sub_1");
        Assert.Equal(SubscriptionTransitionDecision.IgnoredInvalidTransition, rejected.Decision);

        // Yeni abonelik kimliğiyle yeniden abone olunabilir.
        var allowed = SubscriptionStateMachine.Evaluate(
            currentStatus: SubscriptionStatus.Cancelled,
            incomingStatus: SubscriptionStatus.Active,
            lastEventOccurredAt: T1,
            incomingOccurredAt: T2,
            currentExternalSubscriptionId: "sub_1",
            incomingExternalSubscriptionId: "sub_2");
        Assert.Equal(SubscriptionTransitionDecision.Apply, allowed.Decision);
        Assert.Equal(SubscriptionStatus.Active, allowed.TargetStatus);
    }
}
