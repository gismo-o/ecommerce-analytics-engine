using ECommerceAnalytics.Application.Stores.Finance;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ECommerceAnalytics.Application.Stores.Importing;

public static class SalesImportRules
{
    public static ParsedSales ValidateTotals(ParsedSales parsed)
    {
        if (parsed.ErrorCount > 0) return parsed;
        try { foreach (var line in parsed.Lines) SalesFinancialRules.ValidateTaxes(line); }
        catch (SalesFinancialException) { return new([], [new(0, "taxes", "Ürün, vergi ve iade tutarları birbiriyle uyuşmuyor.")], 1); }
        var paid = parsed.Lines.Where(x => x.Status == "paid").ToArray();
        return paid.Sum(x => x.Gross) > 1_000_000_000_000m || paid.Sum(x => x.Taxes?.Amount ?? 0) > 1_000_000_000_000m
            ? new([], [new(0, "total", "Bu sürümde ürün veya vergi toplamı 1 trilyonu aşamaz.")], 1)
            : parsed;
    }
    public static PreviewResponse Summarize(ImportPreview p, string currency)
    {
        var paid = p.Lines.Where(x => x.Status == "paid").ToArray();
        return new(p.Id, p.ExpiresAt, p.BaseVersion, p.Lines.Count,
            paid.Select(x => x.OrderNumber).Distinct().Count(), p.Lines.Count(x => x.Status == "pending"),
            p.Lines.Count(x => x.Status == "cancelled"), paid.Count(x => x.CustomerCode is null),
            paid.Sum(x => x.Gross), paid.Sum(x => x.RefundAmount), paid.Sum(x => x.Gross - x.RefundAmount), currency, p.Source, SalesFinancialRules.SummarizeTaxes(p.Lines, paid));
    }
    public static string Fingerprint(IReadOnlyList<SalesLine> lines)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value); Span<byte> size = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(size, bytes.Length); hash.AppendData(size); hash.AppendData(bytes);
        }
        var hasTaxes = lines.Any(x => x.Taxes is not null);
        Add(hasTaxes ? "mapped-sales-v2-tax" : "mapped-sales-v1");
        foreach (var x in lines.OrderBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.LineNumber))
        {
            Add(x.OrderNumber); Add(x.LineNumber.ToString(CultureInfo.InvariantCulture)); Add(x.OrderedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            Add(x.CustomerCode ?? ""); Add(x.Sku); Add(x.ProductName); Add(x.Quantity.ToString(CultureInfo.InvariantCulture));
            Add(x.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture)); Add(x.DiscountAmount.ToString("0.00", CultureInfo.InvariantCulture));
            Add(x.Status); Add(x.RefundAmount.ToString("0.00", CultureInfo.InvariantCulture));
            if (hasTaxes)
            {
                Add(x.Taxes is null ? "unknown" : x.Taxes.IncludedInPrice ? "included" : "excluded");
                Add(x.Taxes?.Amount.ToString("0.00", CultureInfo.InvariantCulture) ?? "");
                Add(x.Taxes?.RefundedAmount.ToString("0.00", CultureInfo.InvariantCulture) ?? "");
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
