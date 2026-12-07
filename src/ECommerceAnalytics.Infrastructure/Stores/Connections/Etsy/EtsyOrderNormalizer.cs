using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Etsy;

public static class EtsyOrderNormalizer
{
    private const int MaxLines = 10_000;

    public static (IReadOnlyList<SalesLine> Lines, int TotalCount) ParsePage(JsonElement root, string expectedCurrency, int currentLineCount = 0)
    {
        var totalCount = root.TryGetProperty("count", out var c) && c.TryGetInt32(out var cnt) ? cnt : 0;
        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return ([], totalCount);

        var lines = new List<SalesLine>();
        foreach (var receipt in results.EnumerateArray())
        {
            if (!receipt.TryGetProperty("receipt_id", out var rid)) continue;
            var orderNumber = $"ETSY-{rid}";
            if (orderNumber.Length > 80) orderNumber = orderNumber[..80];

            var createdTs = receipt.TryGetProperty("create_timestamp", out var ct) && ct.TryGetInt64(out var ts) ? ts : 0;
            if (createdTs <= 0) continue;
            var orderedAt = DateTimeOffset.FromUnixTimeSeconds(createdTs);

            var currency = ReadMoneyCurrency(receipt, "grandtotal") ?? ReadMoneyCurrency(receipt, "subtotal");
            if (!string.IsNullOrWhiteSpace(currency) && !string.Equals(currency, expectedCurrency, StringComparison.OrdinalIgnoreCase))
                continue;

            string? customerCode = null;
            if (receipt.TryGetProperty("buyer_user_id", out var buid) && buid.TryGetInt64(out var bid) && bid > 0)
                customerCode = $"ETSY-{bid}";

            var isPaid = receipt.TryGetProperty("is_paid", out var ip) && ip.ValueKind == JsonValueKind.True;
            var rawStatus = ReadString(receipt, "status", 40) ?? "";
            var (status, isFullRefund) = MapStatus(rawStatus, isPaid);

            var receiptDiscount = ReadMoneyAmount(receipt, "discount_amt");
            if (!receipt.TryGetProperty("transactions", out var txns) || txns.ValueKind != JsonValueKind.Array) continue;

            var receiptLines = new List<SalesLine>();
            var lineIndex = 0;
            foreach (var tx in txns.EnumerateArray())
            {
                if (currentLineCount + lines.Count + receiptLines.Count >= MaxLines) break;
                lineIndex++;

                var quantity = tx.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qv) ? qv : 1;
                if (quantity is < 1 or > 100_000) quantity = 1;

                var unitPrice = Math.Clamp(Math.Round(ReadMoneyAmount(tx, "price"), 2, MidpointRounding.AwayFromZero), 0m, 1_000_000m);
                var sku = ReadString(tx, "sku", 80)
                    ?? (tx.TryGetProperty("listing_id", out var lid) ? $"ETSY-L{lid}" : $"ETSY-{orderNumber}-{lineIndex}");
                if (sku.Length > 80) sku = sku[..80];
                var productName = ReadString(tx, "title", 200) ?? sku;

                receiptLines.Add(new SalesLine(
                    orderNumber, lineIndex, orderedAt, customerCode, sku, productName,
                    quantity, unitPrice, 0m, status, 0m));
            }

            if (receiptDiscount > 0 && receiptLines.Count > 0)
            {
                var remaining = receiptDiscount;
                for (var i = 0; i < receiptLines.Count && remaining > 0; i++)
                {
                    var line = receiptLines[i];
                    var lineGross = Math.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero);
                    var alloc = Math.Min(lineGross, remaining);
                    receiptLines[i] = line with { DiscountAmount = alloc };
                    remaining -= alloc;
                }
            }

            if (isFullRefund && status == "paid")
            {
                for (var i = 0; i < receiptLines.Count; i++)
                {
                    var line = receiptLines[i];
                    receiptLines[i] = line with { RefundAmount = line.Gross };
                }
            }

            lines.AddRange(receiptLines);
        }

        return (lines, totalCount);
    }

    private static (string Status, bool IsFullRefund) MapStatus(string raw, bool isPaid)
    {
        if (raw.Equals("Canceled", StringComparison.OrdinalIgnoreCase) || raw.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            return ("cancelled", false);
        if (raw.Equals("Fully Refunded", StringComparison.OrdinalIgnoreCase) || raw.Equals("Refunded", StringComparison.OrdinalIgnoreCase))
            return ("paid", true);
        if (!isPaid && raw.Equals("Open", StringComparison.OrdinalIgnoreCase))
            return ("pending", false);
        return ("paid", false);
    }

    private static decimal ReadMoneyAmount(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Object) return 0m;
        if (!prop.TryGetProperty("amount", out var amt) || !amt.TryGetDecimal(out var amount)) return 0m;
        var divisor = prop.TryGetProperty("divisor", out var div) && div.TryGetDecimal(out var d) && d > 0 ? d : 100m;
        return Math.Round(amount / divisor, 2, MidpointRounding.AwayFromZero);
    }

    private static string? ReadMoneyCurrency(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Object) return null;
        return ReadString(prop, "currency_code", 10);
    }

    private static string? ReadString(JsonElement el, string name, int maxLength)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return null;
        var val = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(val)) return null;
        return val.Length <= maxLength ? val : val[..maxLength];
    }
}
