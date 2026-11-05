namespace ECommerceAnalytics.Application.Retail;

public sealed record RetailSourceLine(
    int SourceRow, string InvoiceNo, string StockCode, string? Description,
    int Quantity, DateTime InvoiceDate, decimal UnitPrice, string? CustomerId, string Country);

public static class RetailRules
{
    public const string Version = "uci-retail-v1";
    public const string SourceSha256 = "43465a06f2ccf7c8b5bd2892bc7defb52f97487934fe93b16ae4c3936424676d";
    public const int SourceRows = 541909;
    private static readonly HashSet<string> NonMerchandise = new(StringComparer.OrdinalIgnoreCase)
    {
        "POST", "DOT", "C2", "D", "M", "S", "BANK CHARGES", "AMAZONFEE", "CRUK", "B"
    };

    public static string Classify(RetailSourceLine line, bool duplicate)
    {
        if (duplicate) return "duplicate";
        if (line.UnitPrice <= 0 || line.Quantity == 0 || string.IsNullOrWhiteSpace(line.Description)) return "non_revenue";
        if (NonMerchandise.Contains(line.StockCode) || line.StockCode.StartsWith("gift_", StringComparison.OrdinalIgnoreCase)) return "non_merchandise";
        var invoice = line.InvoiceNo;
        var credit = invoice.StartsWith('C') || invoice.StartsWith('c');
        var digits = credit ? invoice[1..] : invoice;
        if (digits.Length != 6 || digits.Any(c => !char.IsAsciiDigit(c))) return "adjustment";
        if (credit && line.Quantity < 0) return "credit";
        if (!credit && line.Quantity > 0) return "sale";
        return "adjustment";
    }

    public static string Segment(int recencyDays, long purchaseInvoices) =>
        recencyDays > 90 ? "at_risk" :
        purchaseInvoices >= 3 && recencyDays <= 60 ? "loyal" :
        purchaseInvoices == 1 && recencyDays <= 30 ? "new" : "active";
}
