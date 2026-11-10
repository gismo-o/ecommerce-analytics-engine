using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Finance;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.UnitTests.Stores.Finance;

public sealed class SalesFinancialRulesTests
{
    private static SalesLine Line(int quantity = 2, decimal unit = 120, decimal discount = 24, decimal tax = 36, bool included = true) =>
        new("order", 1, DateTimeOffset.Parse("2026-01-20T12:00:00Z"), "customer", "sku", "Ürün", quantity, unit, discount, "paid", 0, new(tax, 0, included));
    private static Dictionary<string, SalesLine> Lines(SalesLine? line = null) => new() { ["line"] = line ?? Line() };
    private static SettledProductRefund Refund(decimal subtotal, decimal tax = 18, decimal amount = 108, int quantity = 1) => new(amount, [new("line", quantity, subtotal, tax)]);

    [Theory]
    [InlineData(90)][InlineData(108)]
    public void Tax_inclusive_refund_basis_requires_both_subtotal_movement_and_successful_payment(decimal rawRefund)
    {
        var line = SalesFinancialRules.ReconcileOrder(Lines(), 216, 108, true, [Refund(rawRefund)])["line"];
        Assert.Equal(180, line.Gross); Assert.Equal(90, line.RefundAmount); Assert.Equal(90, line.Gross - line.RefundAmount);
        Assert.Equal(2, line.Quantity); Assert.Equal(120, line.UnitPrice); Assert.Equal(new SalesLineTaxes(36, 18, true), line.Taxes);
    }
    [Fact]
    public void Tax_exclusive_prices_keep_tax_out_of_product_sales()
    {
        var line = SalesFinancialRules.ReconcileOrder(Lines(Line(unit: 100, discount: 20, included: false)), 180, 90, false, [Refund(90)])["line"];
        Assert.Equal(180, line.Gross); Assert.Equal(90, line.RefundAmount); Assert.Equal(18, line.Taxes!.RefundedAmount);
    }
    [Fact]
    public void Per_unit_rounding_is_not_used_for_partial_refunds()
    {
        var line = SalesFinancialRules.ReconcileOrder(Lines(Line(3, 10, 0, 5)), 30, 20, true, [Refund(8.33m, 1.67m, 10)])["line"];
        Assert.Equal(25, line.Gross); Assert.Equal(16.67m, line.Gross - line.RefundAmount);
        Assert.Equal(3.33m, line.Taxes!.Amount - line.Taxes.RefundedAmount);
    }
    [Fact]
    public void Multiple_refunds_preserve_original_quantity_and_total_tax()
    {
        var line = SalesFinancialRules.ReconcileOrder(Lines(Line(3, 120, 0, 60)), 360, 120, true, [Refund(100, 20, 120), Refund(100, 20, 120)])["line"];
        Assert.Equal(3, line.Quantity); Assert.Equal(300, line.Gross); Assert.Equal(200, line.RefundAmount); Assert.Equal(40, line.Taxes!.RefundedAmount);
    }
    [Fact]
    public void Full_refund_reaches_zero_without_double_counting_tax()
    {
        var line = SalesFinancialRules.ReconcileOrder(Lines(), 216, 0, true, [Refund(180, 36, 216, 2)])["line"];
        Assert.Equal(0, line.Gross - line.RefundAmount); Assert.Equal(line.Taxes!.Amount, line.Taxes.RefundedAmount);
    }
    [Fact]
    public void Different_tax_rates_are_reconciled_as_amounts()
    {
        var input = Lines(Line(1, 120, 0, 20)); input["reduced"] = Line(1, 107, 0, 7) with { LineNumber = 2 };
        var result = SalesFinancialRules.ReconcileOrder(input, 227, 120, true, [new(107, [new("reduced", 1, 100, 7)])]);
        Assert.Equal(200, result.Values.Sum(x => x.Gross)); Assert.Equal(100, result.Values.Sum(x => x.Gross - x.RefundAmount));
        var tax = SalesFinancialRules.SummarizeTaxes(result.Values.ToArray(), result.Values)!;
        Assert.Equal(new ProductTaxSummary(27, 7, 20), tax);
    }
    [Theory]
    [InlineData(216, 108, 90, 18, 118)]
    [InlineData(216, 110, 90, 18, 108)]
    [InlineData(217, 109, 90, 18, 108)]
    [InlineData(216, 108, 108, 18, 126)]
    [InlineData(216, 108, 18, 90, 108)]
    public void Shipping_adjustments_and_inconsistent_tax_cannot_be_guessed(decimal original, decimal current, decimal subtotal, decimal tax, decimal paid)
    {
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(), original, current, true, [Refund(subtotal, tax, paid)]));
    }
    [Fact]
    public void Refund_quantity_and_tax_cannot_exceed_original_amounts()
    {
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(), 216, 0, true, [Refund(180, 36, 216, 3)]));
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(), 216, 108, true, [Refund(70, 38, 108)]));
        var pending = Line() with { Status = "pending" };
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(pending), 216, 108, true, [Refund(90)]));
    }
    [Fact]
    public void Missing_and_duplicate_refund_allocations_are_rejected()
    {
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(), 216, 108, true, [new(108, [])]));
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(), 216, 108, true, [new(108, [new("missing", 1, 90, 18)])]));
        Assert.Throws<SalesFinancialException>(() => SalesFinancialRules.ReconcileOrder(Lines(), 216, 108, true, [new(108, [new("line", 1, 45, 9), new("line", 1, 45, 9)])]));
    }
    [Fact]
    public void Legacy_payload_and_unknown_csv_tax_remain_compatible()
    {
        var csv = Line() with { Taxes = null };
        var json = JsonSerializer.SerializeToNode(csv, new JsonSerializerOptions(JsonSerializerDefaults.Web))!; json.AsObject().Remove("taxes");
        var restored = JsonSerializer.Deserialize<SalesLine>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Null(restored.Taxes); Assert.Equal(216, restored.Gross);
        Assert.Null(SalesFinancialRules.SummarizeTaxes([restored], [restored]));
        Assert.Equal(SalesImportRules.Fingerprint([csv]), SalesImportRules.Fingerprint([restored]));
        Assert.NotEqual(SalesImportRules.Fingerprint([csv]), SalesImportRules.Fingerprint([Line()]));
    }
    [Fact]
    public void Invalid_tax_metadata_cannot_enter_the_persistent_preparation_payload()
    {
        foreach (var tax in new[] { new SalesLineTaxes(-1, 0, true), new SalesLineTaxes(217, 0, true), new SalesLineTaxes(36, 37, true), new SalesLineTaxes(36.001m, 0, true) })
            Assert.True(SalesImportRules.ValidateTotals(new([Line() with { Taxes = tax }], [], 0)).ErrorCount > 0);
    }
    [Fact]
    public void Report_tax_totals_follow_the_selected_period_and_only_paid_orders()
    {
        var paid = Line() with { OrderedAt = DateTimeOffset.Parse("2026-01-20T12:00:00Z"), RefundAmount = 90, Taxes = new(36, 18, true) };
        var pending = Line() with { OrderNumber = "pending", Status = "pending" };
        var otherMonth = Line() with { OrderNumber = "other", OrderedAt = DateTimeOffset.Parse("2026-02-20T12:00:00Z") };
        var store = new Store(Guid.NewGuid(), "Deneme", "TRY", "UTC", Guid.NewGuid(), 1, DateTime.UtcNow);
        var report = JsonSerializer.SerializeToElement(StoreReportBuilder.Build(store, [paid, pending, otherMonth], "2026-01"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var summary = report.GetProperty("summary"); Assert.Equal(90m, summary.GetProperty("netSales").GetDecimal());
        var tax = summary.GetProperty("taxes"); Assert.Equal(36, tax.GetProperty("salesTax").GetDecimal()); Assert.Equal(18, tax.GetProperty("refundedTax").GetDecimal()); Assert.Equal(18, tax.GetProperty("netTax").GetDecimal());
    }
    [Fact]
    public void Aggregate_tax_limit_is_checked_before_summary_creation()
    {
        var row = Line(1, 100, 0, 1_000_000_000_000m, false);
        var result = SalesImportRules.ValidateTotals(new([row, row with { OrderNumber = "another" }], [], 0));
        Assert.Equal(1, result.ErrorCount); Assert.Empty(result.Lines);
    }
}
