using System.Globalization;
using System.Text.RegularExpressions;

namespace ECommerceAnalytics.Application.Stores.Importing;

// Şablon ve eşlenmiş dosyalar aynı finansal kurallardan geçer.
public static partial class CanonicalSalesValidator
{
    public static ParsedSales Validate(IEnumerable<string[]> records)
    {
        var rows = new List<SalesLine>();
        var errors = new List<CsvError>();
        var count = 0;
        void Error(int row, string field, string message)
        { count++; if (errors.Count < 50) errors.Add(new(row, field, message)); }
        var keys = new HashSet<(string, int)>();
        var orders = new Dictionary<string, (DateTimeOffset, string?, string)>();
        var row = 1;
        foreach (var record in records)
        {
            row++;
            if (row > StoreService.MaxRows + 1)
            { Error(row, "file", "En fazla 10.000 satış satırı kabul edilir."); break; }
            if (record.Length != 11) { Error(row, "file", "Her satır tam olarak 11 alan içermelidir."); continue; }
            var f = record.Select(x => x.Trim()).ToArray();
            var before = count;
            foreach (var (index, name, max, optional) in new[] {
                (0, "order_number", 80, false), (3, "customer_code", 80, true),
                (4, "sku", 80, false), (5, "product_name", 200, false) })
                if ((!optional && f[index].Length == 0) || f[index].Length > max || f[index].Any(char.IsControl))
                    Error(row, name, $"Alan en fazla {max} karakter olmalı; kontrol karakteri içeremez.");
            if (!int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var line) || line is < 1 or > 100_000)
                Error(row, "line_number", "1–100000 arasında tam sayı olmalıdır.");
            var validDate = TryTimestamp(f[2], out var date);
            if (!validDate) Error(row, "ordered_at", "Tarih okunamadı. Dosyanın tarih biçimini kontrol edin.");
            else if (date.Year is < 2000 or > 2099) Error(row, "ordered_at", "Yıl 2000–2099 arasında olmalıdır.");
            if (!int.TryParse(f[6], NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity is < 1 or > 100_000)
                Error(row, "quantity", "Adet 1–100000 arasında tam sayı olmalıdır.");
            decimal Amount(int i, string name)
            {
                if (!Money().IsMatch(f[i]) || !decimal.TryParse(f[i], NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var v) || v > 1_000_000m)
                { Error(row, name, "0–1000000 arasında, nokta ile en fazla iki ondalık kullanın."); return 0; }
                return v;
            }
            var monetaryBefore = count;
            var price = Amount(7, "unit_price"); var discount = Amount(8, "discount_amount"); var refund = Amount(10, "refund_amount");
            if (f[9] is not ("paid" or "pending" or "cancelled")) Error(row, "status", "paid, pending veya cancelled kullanın.");
            var validAmounts = count == monetaryBefore && quantity is >= 1 and <= 100_000;
            if (validAmounts && discount > quantity * price) Error(row, "discount_amount", "İndirim satır tutarını aşamaz.");
            if (validAmounts && (refund > quantity * price - discount || (f[9] != "paid" && refund != 0)))
                Error(row, "refund_amount", "İade, ödenmiş satırın indirim sonrası tutarını aşamaz.");
            if (count != before) continue;
            var customer = string.IsNullOrEmpty(f[3]) ? null : f[3];
            if (!keys.Add((f[0], line))) Error(row, "line_number", "Aynı sipariş ve satır numarası dosyada tekrarlanamaz.");
            var order = (date, customer, f[9]);
            if (orders.TryGetValue(f[0], out var original) && original != order)
                Error(row, "order_number", "Siparişin tarih, müşteri ve durumu bütün satırlarda aynı olmalıdır.");
            orders[f[0]] = order;
            rows.Add(new(f[0], line, date.ToUniversalTime(), customer, f[4], f[5], quantity, price, discount, f[9], refund));
        }
        if (rows.Count == 0 && count == 0) Error(2, "file", "En az bir satış satırı gereklidir.");
        if (rows.Count > 0 && (rows.Max(x => x.OrderedAt) - rows.Min(x => x.OrderedAt)).TotalDays > 1826)
            Error(0, "ordered_at", "Tek dosyanın tarih aralığı en fazla beş yıl olabilir.");
        return new(count == 0 ? rows : [], errors, count);
    }
    public static bool TryTimestamp(string text, out DateTimeOffset value)
    {
        value = default;
        return Timestamp().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Timestamp();
    [GeneratedRegex(@"^(?:0|[1-9]\d{0,6})(?:\.\d{1,2})?$")]
    private static partial Regex Money();
}
