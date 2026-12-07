using ECommerceAnalytics.Application.Billing;

namespace ECommerceAnalytics.UnitTests.Billing;

public sealed class PlanCatalogTests
{
    [Theory]
    [InlineData(null, null, "free", 3, 60)]
    [InlineData("free", "active", "free", 3, 60)]
    [InlineData("pro", "active", "pro", 10, 90)]
    [InlineData("pro", "trialing", "pro", 10, 90)]
    [InlineData("pro", "past_due", "free", 3, 60)]
    [InlineData("business", "active", "business", 50, 90)]
    [InlineData("business", "cancelled", "free", 3, 60)]
    public void Resolve_enforces_active_or_trialing_status_and_defaults_to_free(
        string? code, string? status, string expectedCode, int expectedStores, int expectedDays)
    {
        var plan = PlanCatalog.Resolve(code, status);
        Assert.Equal(expectedCode, plan.Code);
        Assert.Equal(expectedStores, plan.MaxStores);
        Assert.Equal(expectedDays, plan.MaxSyncDays);
    }
}
