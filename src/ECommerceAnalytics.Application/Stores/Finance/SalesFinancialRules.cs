namespace ECommerceAnalytics.Application.Stores.Finance;

public sealed record SalesLineTaxes(decimal Amount, decimal RefundedAmount, bool IncludedInPrice);
public sealed record ProductTaxSummary(decimal SalesTax, decimal RefundedTax, decimal NetTax);
public sealed record ProductRefundLine(string LineId, int Quantity, decimal Subtotal, decimal Tax);
public sealed record SettledProductRefund(decimal Amount, IReadOnlyList<ProductRefundLine> Lines);
public sealed class SalesFinancialException() : Exception("Ürün, vergi ve iade tutarları birbiriyle uyuşmuyor.");

public static class SalesFinancialRules
{
    private const decimal MaxAmount = 1_000_000_000_000m;
    private static void Require(bool valid) { if (!valid) throw new SalesFinancialException(); }
    private static bool Money(decimal amount) => amount is >= 0 and <= MaxAmount && decimal.Round(amount, 2) == amount;

    public static void ValidateTaxes(SalesLine line)
    {
        if (line.Taxes is not { } tax) return;
        Require(Money(tax.Amount) && Money(tax.RefundedAmount) && tax.RefundedAmount <= tax.Amount);
        Require(line.PriceAfterDiscount >= 0 && (!tax.IncludedInPrice || tax.Amount <= line.PriceAfterDiscount));
        Require(line.RefundAmount >= 0 && line.RefundAmount <= line.Gross);
        Require(line.Status == "paid" || tax.RefundedAmount == 0);
    }
    public static ProductTaxSummary? SummarizeTaxes(IReadOnlyList<SalesLine> history, IEnumerable<SalesLine> selected)
    {
        if (history.Count == 0 || history.Any(x => x.Taxes is null)) return null;
        decimal sales = 0, refunded = 0;
        foreach (var line in selected)
        {
            ValidateTaxes(line);
            sales += line.Taxes!.Amount; refunded += line.Taxes.RefundedAmount;
        }
        return new(sales, refunded, sales - refunded);
    }

    public static IReadOnlyDictionary<string, SalesLine> ReconcileOrder(
        IReadOnlyDictionary<string, SalesLine> input, decimal originalSubtotal, decimal currentSubtotal,
        bool taxesIncluded, IReadOnlyList<SettledProductRefund> refunds)
    {
        Require(input.Count > 0 && Money(originalSubtotal) && Money(currentSubtotal) && currentSubtotal <= originalSubtotal);
        Require(input.Values.All(x => x.Taxes is not null && x.Taxes.IncludedInPrice == taxesIncluded && x.Taxes.RefundedAmount == 0 && x.RefundAmount == 0));
        foreach (var line in input.Values) ValidateTaxes(line);
        Require(input.Values.Sum(x => x.PriceAfterDiscount) == originalSubtotal);
        var rawSubtotal = refunds.Sum(x => x.Lines.Sum(l => l.Subtotal));
        var refundedTax = refunds.Sum(x => x.Lines.Sum(l => l.Tax));
        var transferred = refunds.Sum(x => x.Amount);
        Require(Money(rawSubtotal) && Money(refundedTax) && Money(transferred));
        var change = originalSubtotal - currentSubtotal;
        // Satırın iade ara toplamının vergi esasını tahmin etme; üç bağımsız toplamı eşleştir.
        var includesRefundTax = taxesIncluded && refundedTax > 0 && rawSubtotal == change && transferred == change;
        var excludesRefundTax = rawSubtotal + (taxesIncluded ? refundedTax : 0) == change && transferred == rawSubtotal + refundedTax;
        Require(includesRefundTax || excludesRefundTax);
        var result = input.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        var quantities = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var refund in refunds)
        {
            Require(refund.Lines.Count > 0 && Money(refund.Amount)); decimal settled = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in refund.Lines)
            {
                Require(seen.Add(item.LineId) && result.ContainsKey(item.LineId));
                var line = result[item.LineId]; var tax = line.Taxes!;
                Require(item.Quantity > 0 && item.Quantity <= line.Quantity && Money(item.Subtotal) && Money(item.Tax));
                var quantity = checked(quantities.GetValueOrDefault(item.LineId) + item.Quantity);
                Require(quantity <= line.Quantity && line.Status == "paid"); quantities[item.LineId] = quantity;
                var product = item.Subtotal - (includesRefundTax ? item.Tax : 0);
                Require(product >= 0);
                settled += product + item.Tax;
                var next = line with { RefundAmount = line.RefundAmount + product, Taxes = tax with { RefundedAmount = tax.RefundedAmount + item.Tax } };
                ValidateTaxes(next); result[item.LineId] = next;
            }
            Require(settled == refund.Amount);
        }
        var normalized = result.Values.Sum(x => x.RefundAmount);
        Require(normalized + (taxesIncluded ? refundedTax : 0) == change && normalized + refundedTax == transferred);
        return result;
    }
}
