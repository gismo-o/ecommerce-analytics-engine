using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores;

namespace ECommerceAnalytics.UnitTests.Stores;

public sealed class StoreImportTests
{
    private const string Row = "S1,1,2026-02-01T00:30:00+03:00,C1,P1,Ürün,2,150.00,10.00,paid,20.00";
    private static ParsedSales Parse(string body) => new SalesCsvParser().Parse(Encoding.UTF8.GetBytes(StoreService.CsvHeader + "\n" + body));
    [Fact]
    public void Quoted_product_and_anonymous_sale_are_valid()
    {
        var result = Parse(Row.Replace("C1,P1,Ürün", ",P1,\"Ürün, özel\""));
        Assert.Equal(0, result.ErrorCount); var line = Assert.Single(result.Lines);
        Assert.Null(line.CustomerCode); Assert.Equal("Ürün, özel", line.ProductName);
        Assert.Equal(270, line.Gross - line.RefundAmount);
        Assert.Equal(DateTimeOffset.Parse("2026-01-31T21:30:00Z"), line.OrderedAt);
    }
    [Theory]
    [InlineData("150.00", "-10.00")]
    [InlineData("150.00", "150.001")]
    [InlineData("paid,20.00", "pending,20.00")]
    [InlineData("paid,20.00", "paid,300.00")]
    [InlineData("2026-02-01T00:30:00+03:00", "2026-02-01 00:30:00")]
    [InlineData("2,150.00", "-2,150.00")]
    [InlineData("Ürün", "\"Unclosed")]
    public void Invalid_financial_date_and_csv_values_reject_whole_file(string before, string after)
    {
        var result = Parse(Row.Replace(before, after));
        Assert.True(result.ErrorCount > 0); Assert.Empty(result.Lines);
    }
    [Fact]
    public void Duplicate_keys_and_inconsistent_order_headers_are_rejected()
    {
        Assert.True(Parse(Row + "\n" + Row).ErrorCount > 0);
        Assert.True(Parse(Row + "\n" + Row.Replace("S1,1", "S1,2").Replace("C1", "C2")).ErrorCount > 0);
    }
    [Fact]
    public void Tenant_column_and_invalid_utf8_are_rejected()
    {
        var parser = new SalesCsvParser();
        Assert.True(parser.Parse(Encoding.UTF8.GetBytes(StoreService.CsvHeader + ",owner_id\n" + Row + ",other")).ErrorCount > 0);
        Assert.True(parser.Parse([0xFF, 0xFE]).ErrorCount > 0);
    }
    [Fact]
    public void Errors_are_capped_and_rows_are_not_silently_skipped()
    {
        var result = Parse(string.Join('\n', Enumerable.Repeat(Row.Replace("150.00", "x"), 100)));
        Assert.Equal(100, result.ErrorCount); Assert.Equal(50, result.Errors.Count); Assert.Empty(result.Lines);
    }
    [Fact]
    public void Report_uses_store_local_day_and_refunds_without_fabricating_return_quantity()
    {
        var lines = Parse(Row).Lines;
        var store = new Store(Guid.NewGuid(), "Test", "TRY", "Europe/Istanbul", Guid.NewGuid(), 1, DateTime.UtcNow);
        var report = StoreReportBuilder.Build(store, lines, "2026-02");
        var json = JsonSerializer.SerializeToElement(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(270, json.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Equal("2026-02-01", json.GetProperty("daily")[0].GetProperty("date").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("products")[0].GetProperty("creditedUnits").ValueKind);
        Assert.Equal("TRY", json.GetProperty("currency").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("cohorts")[0].GetProperty("cells")[1].ValueKind);
    }
    [Fact]
    public void Anonymous_sales_count_distinct_paid_orders_in_the_selected_local_month()
    {
        var line = Assert.Single(Parse(Row).Lines) with { CustomerCode = null };
        SalesLine[] lines = [line, line with { LineNumber = 2 }, line with { OrderNumber = "S2", CustomerCode = "C2" },
            line with { OrderNumber = "S3", Status = "cancelled", RefundAmount = 0 },
            line with { OrderNumber = "S4", OrderedAt = line.OrderedAt.AddDays(-1) }];
        var store = new Store(Guid.NewGuid(), "Deneme", "TRY", "Europe/Istanbul", Guid.NewGuid(), 1, DateTime.UtcNow);
        var report = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, lines, "2026-02"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var summary = report.GetProperty("summary");
        Assert.Equal(2, summary.GetProperty("anonymousSaleLines").GetInt32());
        var anonymous = summary.GetProperty("anonymousSales");
        Assert.Equal(1, anonymous.GetProperty("orderCount").GetInt32());
        Assert.Equal(540m, anonymous.GetProperty("netSales").GetDecimal());
        Assert.Equal(810m, summary.GetProperty("netSales").GetDecimal());
    }
    [Fact]
    public void Volume_ranking_includes_a_low_revenue_product_outside_the_sales_ranking()
    {
        var template = Assert.Single(Parse(Row).Lines) with { DiscountAmount = 0, RefundAmount = 0 };
        var lines = Enumerable.Range(0, 100).Select(i => template with { Sku = $"P{i:D3}", LineNumber = i + 1 })
            .Append(template with { Sku = "UCUZ", LineNumber = 101, Quantity = 99, UnitPrice = 1 }).ToArray();
        var store = new Store(Guid.NewGuid(), "Deneme", "TRY", "Europe/Istanbul", Guid.NewGuid(), 1, DateTime.UtcNow);
        var report = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, lines, "all"));
        Assert.DoesNotContain(report.GetProperty("products").EnumerateArray(), p => p.GetProperty("sku").GetString() == "UCUZ");
        var volume = report.GetProperty("productsByUnits");
        Assert.Equal(100, volume.GetArrayLength());
        Assert.Equal("UCUZ", volume[0].GetProperty("sku").GetString());
        Assert.Equal("P000", volume[1].GetProperty("sku").GetString());
    }

    [Fact]
    public void Segment_rankings_include_customers_outside_the_overall_top_hundred()
    {
        var template = Assert.Single(Parse(Row).Lines);
        var lines = Enumerable.Range(0, 101).Select(i => template with
        {
            OrderNumber = $"O{i:D3}", CustomerCode = $"C{i:D3}", OrderedAt = template.OrderedAt.AddMonths(5)
        }).Append(template with { CustomerCode = "Eski", UnitPrice = 30 }).ToArray();
        var store = new Store(Guid.NewGuid(), "Deneme", "TRY", "Europe/Istanbul", Guid.NewGuid(), 1, DateTime.UtcNow);
        var report = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, lines, "all"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var overall = report.GetProperty("customers");
        Assert.Equal(100, overall.GetArrayLength());
        Assert.Equal("C099", overall[99].GetProperty("id").GetString());
        var groups = report.GetProperty("segments").EnumerateArray().ToDictionary(g => g.GetProperty("key").GetString()!);
        Assert.Equal(101, groups["new"].GetProperty("count").GetInt32());
        Assert.Equal(100, groups["new"].GetProperty("customers").GetArrayLength());
        Assert.Equal("Eski", Assert.Single(groups["at_risk"].GetProperty("customers").EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    public void Onboarding_sample_reconciles_to_independently_recorded_totals()
    {
        using var stream = typeof(StoreImportTests).Assembly.GetManifestResourceStream("StoreSalesSample.csv")!;
        using var reader = new StreamReader(stream);
        var parsed = new SalesCsvParser().Parse(Encoding.UTF8.GetBytes(reader.ReadToEnd()));
        Assert.Equal(0, parsed.ErrorCount); Assert.Equal(8, parsed.Lines.Count);
        var store = new Store(Guid.NewGuid(), "Kurgu örnek", "TRY", "Europe/Istanbul", Guid.NewGuid(), 1, DateTime.UtcNow);
        var report = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, parsed.Lines, "all"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var summary = report.GetProperty("summary");
        Assert.Equal(1220m, summary.GetProperty("grossSales").GetDecimal());
        Assert.Equal(50m, summary.GetProperty("credits").GetDecimal());
        Assert.Equal(1170m, summary.GetProperty("netSales").GetDecimal());
        Assert.Equal(5, summary.GetProperty("invoiceCount").GetInt32());
        Assert.Equal(2, summary.GetProperty("customerCount").GetInt32());
        Assert.Equal(9, summary.GetProperty("unitsSold").GetInt32());
    }
    [Fact]
    public void Preview_cache_cannot_be_read_by_another_account_or_store()
    {
        using var cache = new ImportPreviewCache();
        var preview = new ImportPreview(Guid.NewGuid(), Guid.NewGuid(), "owner-a", 0, "hash", DateTimeOffset.UtcNow.AddMinutes(15), Parse(Row).Lines);
        cache.Put(preview);
        Assert.NotNull(cache.Get(preview.Id, "owner-a", preview.StoreId));
        Assert.Null(cache.Get(preview.Id, "owner-b", preview.StoreId));
        Assert.Null(cache.Get(preview.Id, "owner-a", Guid.NewGuid()));
    }
}
