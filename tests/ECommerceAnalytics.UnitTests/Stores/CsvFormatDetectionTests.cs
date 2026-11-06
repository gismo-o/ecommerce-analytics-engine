using System.Text;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Infrastructure.Stores.Importing;

namespace ECommerceAnalytics.UnitTests.Stores;

public sealed class CsvFormatDetectionTests
{
    private static readonly SalesCsvMapper Mapper = new(new CsvTableReader());
    private static byte[] Fixture(string name)
    {
        using var stream = typeof(CsvFormatDetectionTests).Assembly.GetManifestResourceStream(name)!;
        using var memory = new MemoryStream(); stream.CopyTo(memory); return memory.ToArray();
    }
    private static byte[] File(params (string Date, string Price)[] rows) => Encoding.UTF8.GetBytes(
        StoreService.CsvHeader.Replace(',', ';') + "\n" + string.Join('\n', rows.Select((row, n) =>
            $"S{n + 1};1;{row.Date};C1;P1;Ürün;1;{row.Price};0;paid;0")));

    [Theory]
    [InlineData("StoreSalesSample.csv", "invariant", "iso")]
    [InlineData("StoreSalesTurkish.csv", "tr-TR", "dd.MM.yyyy HH:mm:ss")]
    [InlineData("StoreSalesReordered.csv", "invariant", "iso")]
    public void Recognized_files_are_ready_without_manual_date_or_number_selection(string name, string numbers, string dates)
    {
        var bytes = Fixture(name); var inspection = Mapper.Inspect(bytes, "auto"); var format = inspection.Formats!;
        Assert.Equal(numbers, format.NumberFormat); Assert.Equal(dates, format.DateFormat);
        var definition = new CsvMappingDefinition(1, inspection.Delimiter, format.NumberFormat!, format.DateFormat!, inspection.Headers,
            inspection.SuggestedColumns, new Dictionary<string, string> { ["paid"] = "paid", ["pending"] = "pending", ["cancelled"] = "cancelled", ["Ödendi"] = "paid", ["Bekliyor"] = "pending", ["İptal"] = "cancelled" });
        var result = Mapper.Parse(bytes, definition, "Europe/Istanbul"); Assert.Equal(0, result.ErrorCount);
        Assert.Equal(1170m, result.Lines.Where(x => x.Status == "paid").Sum(x => x.Gross - x.RefundAmount));
    }
    [Fact]
    public void Entire_file_is_checked_instead_of_only_the_five_preview_rows()
    {
        var rows = Enumerable.Repeat(("03/04/2026", "15,50"), 5).Append(("13/04/2026", "15.50")).ToArray();
        var format = Mapper.Inspect(File(rows), "auto").Formats!;
        Assert.Null(format.NumberFormat); Assert.Empty(format.NumberCandidates);
        Assert.Equal("dd/MM/yyyy", format.DateFormat);
    }
    [Fact]
    public void Ambiguous_slash_dates_are_not_silently_guessed()
    {
        var format = Mapper.Inspect(File(("03/04/2026", "10"), ("05/06/2026", "20")), "auto").Formats!;
        Assert.Null(format.DateFormat); Assert.Equal(new[] { "dd/MM/yyyy", "MM/dd/yyyy" }, format.DateCandidates);
        Assert.Equal("invariant", format.NumberFormat);
    }
    [Fact]
    public void Integer_only_values_are_safe_in_both_numeric_locales()
    {
        var format = Mapper.Inspect(File(("2026-01-10", "150")), "auto").Formats!;
        Assert.Equal(2, format.NumberCandidates.Count); Assert.Equal("invariant", format.NumberFormat);
    }
    [Theory]
    [InlineData("1,234", "invariant")]
    [InlineData("1.234", "tr-TR")]
    public void Grouping_only_values_are_not_silently_magnified_without_decimal_evidence(string price, string candidate)
    {
        var format = Mapper.Inspect(File(("2026-01-10", price)), "auto").Formats!;
        Assert.Null(format.NumberFormat); Assert.Equal(candidate, Assert.Single(format.NumberCandidates));
    }
    [Fact]
    public void An_unreadable_date_is_not_reported_again_as_an_invalid_year()
    {
        var rows = new[] { new[] { "S1", "1", "not-a-date", "C1", "P1", "Ürün", "1", "10", "0", "paid", "0" } };
        var result = CanonicalSalesValidator.Validate(rows);
        Assert.Single(result.Errors); Assert.Equal("ordered_at", result.Errors[0].Field); Assert.Empty(result.Lines);
    }
}
