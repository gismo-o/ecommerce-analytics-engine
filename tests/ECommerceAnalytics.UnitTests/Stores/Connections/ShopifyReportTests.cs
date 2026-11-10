using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class ShopifyReportTests
{
    [Theory]
    [InlineData("2026-02-14T12:00:00Z", "2026-02-15", 4)]
    [InlineData("2026-02-14T00:00:00Z", "2026-02-14", 4)]
    public void Partial_history_has_no_invented_cohorts_or_unobserved_full_calendar_days(string end, string expectedEnd, int recency)
    {
        var store = new Store(Guid.NewGuid(), "Deneme", "TRY", "UTC", Guid.NewGuid(), 1, DateTime.UtcNow);
        var until = DateTimeOffset.Parse(end);
        var source = new ImportSource("shopify", until.AddDays(-30), until, until.AddMinutes(1), "demo.myshopify.com");
        SalesLine[] lines = [new("1", 1, DateTimeOffset.Parse("2026-01-20T10:00:00Z"), "customer", "p1", "Ürün", 1, 100, 0, "paid", 10),
            new("2", 1, DateTimeOffset.Parse("2026-02-10T10:00:00Z"), "customer", "p1", "Ürün", 1, 100, 0, "paid", 0)];
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var january = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, lines, "2026-01", source), options);
        Assert.Equal("2026-01-15", january.GetProperty("startDate").GetString());
        Assert.Equal("2026-02-01", january.GetProperty("endDate").GetString());
        Assert.Empty(january.GetProperty("cohorts").EnumerateArray());
        var all = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, lines, "all", source), options);
        Assert.Equal(expectedEnd, all.GetProperty("endDate").GetString());
        Assert.Equal(190m, all.GetProperty("summary").GetProperty("netSales").GetDecimal());
        var customer = Assert.Single(all.GetProperty("customers").EnumerateArray());
        Assert.Equal("active", customer.GetProperty("segment").GetString()); Assert.Equal(recency, customer.GetProperty("recencyDays").GetInt32());
        Assert.Equal(source.ShopDomain, all.GetProperty("source").GetProperty("shopDomain").GetString());
    }
}
