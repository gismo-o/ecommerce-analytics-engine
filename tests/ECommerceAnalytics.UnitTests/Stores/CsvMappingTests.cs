using System.Text;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Infrastructure.Stores.Importing;

namespace ECommerceAnalytics.UnitTests.Stores;

public sealed class CsvMappingTests
{
    private static readonly SalesCsvMapper Mapper = new(new CsvTableReader());
    private static byte[] Fixture(string name)
    {
        using var stream = typeof(CsvMappingTests).Assembly.GetManifestResourceStream(name)!;
        using var memory = new MemoryStream(); stream.CopyTo(memory); return memory.ToArray();
    }
    private static CsvMappingDefinition Definition(byte[] bytes, string locale = "invariant", string date = "iso")
    {
        var i = Mapper.Inspect(bytes, "auto");
        return new(1, i.Delimiter, locale, date, i.Headers, i.SuggestedColumns,
            new Dictionary<string, string> { ["paid"] = "paid", ["pending"] = "pending", ["cancelled"] = "cancelled", ["Ödendi"] = "paid", ["Bekliyor"] = "pending", ["İptal"] = "cancelled" });
    }
    [Theory]
    [InlineData("StoreSalesSample.csv", "invariant", "iso")]
    [InlineData("StoreSalesTurkish.csv", "tr-TR", "dd.MM.yyyy HH:mm:ss")]
    [InlineData("StoreSalesReordered.csv", "invariant", "iso")]
    public void Three_layouts_produce_identical_sales(string fixture, string locale, string date)
    {
        var bytes = Fixture(fixture); var parsed = Mapper.Parse(bytes, Definition(bytes, locale, date), "Europe/Istanbul");
        Assert.Equal(0, parsed.ErrorCount); Assert.Equal(8, parsed.Lines.Count);
        var paid = parsed.Lines.Where(x => x.Status == "paid").ToArray();
        Assert.Equal(1220m, paid.Sum(x => x.Gross)); Assert.Equal(50m, paid.Sum(x => x.RefundAmount));
        Assert.Equal(1170m, paid.Sum(x => x.Gross - x.RefundAmount)); Assert.Equal(5, paid.Select(x => x.OrderNumber).Distinct().Count());
        var expected = Mapper.Parse(Fixture("StoreSalesSample.csv"), Definition(Fixture("StoreSalesSample.csv")), "Europe/Istanbul");
        Assert.Equal(expected.Lines.OrderBy(x => x.OrderNumber).ThenBy(x => x.LineNumber), parsed.Lines.OrderBy(x => x.OrderNumber).ThenBy(x => x.LineNumber));
    }
    [Fact]
    public void Changed_column_order_reuses_header_bound_mapping()
    {
        var bytes = Fixture("StoreSalesSample.csv"); var d = Definition(bytes);
        var text = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").Trim().Split('\n').Select(x => string.Join(',', x.Split(',').Reverse()));
        Assert.Equal(0, Mapper.Parse(Encoding.UTF8.GetBytes(string.Join('\n', text)), d, "Europe/Istanbul").ErrorCount);
    }
    [Fact]
    public void Missing_financial_columns_require_explicit_zero_choices()
    {
        var bytes = Fixture("StoreSalesSample.csv"); var d = Definition(bytes);
        var columns = d.Columns.Where(x => x.Key is not ("discount_amount" or "refund_amount")).ToDictionary();
        Assert.Throws<StoreFlowException>(() => CsvMappingPolicy.Validate(d with { Columns = columns }));
        Assert.Equal(0, Mapper.Parse(bytes, d with { Columns = columns, AssumeZeroDiscounts = true, AssumeZeroRefunds = true }, "Europe/Istanbul").ErrorCount);
    }
    [Fact]
    public void Generated_line_numbers_and_constant_status_require_explicit_choices()
    {
        var bytes = Fixture("StoreSalesSample.csv"); var d = Definition(bytes);
        var columns = d.Columns.Where(x => x.Key is not ("line_number" or "status")).ToDictionary();
        Assert.Throws<StoreFlowException>(() => CsvMappingPolicy.Validate(d with { Columns = columns }));
        var parsed = Mapper.Parse(bytes, d with { Columns = columns, GenerateLineNumbers = true, DefaultStatus = "paid" }, "Europe/Istanbul");
        Assert.Equal(0, parsed.ErrorCount); Assert.All(parsed.Lines, x => Assert.Equal("paid", x.Status));
        Assert.Equal(new[] { 1, 2 }, parsed.Lines.Where(x => x.OrderNumber == "ORNEK-1001").Select(x => x.LineNumber));
    }
    [Theory]
    [InlineData("150.00", "\"1,50.00\"")]
    [InlineData("150.00", "150.001")]
    [InlineData("150.00", "-150.00")]
    [InlineData("paid", "unknown")]
    public void Malformed_values_do_not_publish_partial_rows(string before, string after)
    {
        var bytes = Fixture("StoreSalesSample.csv"); var d = Definition(bytes);
        var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace(before, after));
        var result = Mapper.Parse(changed, d, "Europe/Istanbul");
        Assert.True(result.ErrorCount > 0); Assert.Empty(result.Lines);
    }
    [Fact]
    public void Locale_grouping_is_validated_and_not_blindly_stripped()
    {
        var bytes = Fixture("StoreSalesTurkish.csv"); var d = Definition(bytes, "tr-TR", "dd.MM.yyyy HH:mm:ss");
        var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("150,00", "1.150,50"));
        Assert.Equal(0, Mapper.Parse(changed, d, "Europe/Istanbul").ErrorCount);
        var bad = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("150,00", "1.15,50"));
        Assert.True(Mapper.Parse(bad, d, "Europe/Istanbul").ErrorCount > 0);
    }
    [Fact]
    public void Dst_gap_and_ambiguous_local_times_are_rejected()
    {
        var bytes = Fixture("StoreSalesTurkish.csv"); var d = Definition(bytes, "tr-TR", "dd.MM.yyyy HH:mm:ss");
        foreach (var date in new[] { "29.03.2026 01:30:00", "25.10.2026 01:30:00" })
        {
            var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("10.01.2026 14:30:00", date));
            var result = Mapper.Parse(changed, d, "Europe/London");
            Assert.Contains(result.Errors, x => x.Field == "ordered_at"); Assert.Empty(result.Lines);
        }
    }
    [Fact]
    public void Invalid_encoding_headers_and_tenant_destinations_are_rejected()
    {
        Assert.Throws<StoreFlowException>(() => Mapper.Inspect([0xff, 0xfe], "auto"));
        Assert.Throws<StoreFlowException>(() => Mapper.Inspect(Encoding.UTF8.GetBytes("A,A\n1,2"), "comma"));
        var bytes = Fixture("StoreSalesSample.csv"); var d = Definition(bytes);
        var columns = new Dictionary<string, string>(d.Columns) { ["owner_id"] = d.ExpectedHeaders[0] };
        Assert.Throws<StoreFlowException>(() => CsvMappingPolicy.Validate(d with { Columns = columns }));
        Assert.Throws<StoreFlowException>(() => Mapper.Parse(bytes, d with { ExpectedHeaders = ["different"] }, "Europe/Istanbul"));
    }
    [Fact]
    public void Unknown_status_targets_and_case_ambiguous_mappings_are_rejected()
    {
        var bytes = Fixture("StoreSalesSample.csv"); var d = Definition(bytes);
        Assert.Throws<StoreFlowException>(() => CsvMappingPolicy.Validate(d with { StatusMappings = new Dictionary<string, string> { ["paid"] = "completed" } }));
        Assert.Throws<StoreFlowException>(() => CsvMappingPolicy.Validate(d with { StatusMappings = new Dictionary<string, string> { ["paid"] = "paid", ["PAID"] = "pending" } }));
    }
}
