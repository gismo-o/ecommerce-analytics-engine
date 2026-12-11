using ECommerceAnalytics.Domain.Billing;

namespace ECommerceAnalytics.UnitTests.Billing;

public sealed class PaymentStateMachineTests
{
    [Theory]
    [InlineData(PaymentIntentStatus.Created, PaymentIntentStatus.Pending)]
    [InlineData(PaymentIntentStatus.Created, PaymentIntentStatus.Cancelled)]
    [InlineData(PaymentIntentStatus.Created, PaymentIntentStatus.Expired)]
    [InlineData(PaymentIntentStatus.Pending, PaymentIntentStatus.Processing)]
    [InlineData(PaymentIntentStatus.Pending, PaymentIntentStatus.Succeeded)]
    [InlineData(PaymentIntentStatus.Pending, PaymentIntentStatus.Failed)]
    [InlineData(PaymentIntentStatus.Pending, PaymentIntentStatus.Expired)]
    [InlineData(PaymentIntentStatus.Processing, PaymentIntentStatus.Succeeded)]
    [InlineData(PaymentIntentStatus.Processing, PaymentIntentStatus.Failed)]
    public void Evaluate_allows_valid_payment_transitions(PaymentIntentStatus from, PaymentIntentStatus to)
    {
        var result = PaymentStateMachine.Evaluate(from, to);
        Assert.True(result.Allowed);
        Assert.Null(result.Reason);
    }

    [Theory]
    [InlineData(PaymentIntentStatus.Succeeded, PaymentIntentStatus.Pending)]
    [InlineData(PaymentIntentStatus.Succeeded, PaymentIntentStatus.Failed)]
    [InlineData(PaymentIntentStatus.Succeeded, PaymentIntentStatus.Cancelled)]
    [InlineData(PaymentIntentStatus.Failed, PaymentIntentStatus.Succeeded)]
    [InlineData(PaymentIntentStatus.Expired, PaymentIntentStatus.Succeeded)]
    [InlineData(PaymentIntentStatus.Cancelled, PaymentIntentStatus.Pending)]
    [InlineData(PaymentIntentStatus.Created, PaymentIntentStatus.Succeeded)]
    [InlineData(PaymentIntentStatus.Processing, PaymentIntentStatus.Pending)]
    [InlineData(PaymentIntentStatus.Pending, PaymentIntentStatus.Pending)]
    public void Evaluate_blocks_invalid_and_terminal_transitions(PaymentIntentStatus from, PaymentIntentStatus to)
    {
        var result = PaymentStateMachine.Evaluate(from, to);
        Assert.False(result.Allowed);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public void Parse_and_ToDbValue_roundtrip_all_statuses()
    {
        foreach (var status in Enum.GetValues<PaymentIntentStatus>())
        {
            var db = PaymentStateMachine.ToDbValue(status);
            Assert.Equal(status, PaymentStateMachine.Parse(db));
        }
    }
}
