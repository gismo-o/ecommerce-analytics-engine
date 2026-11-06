using System.Globalization;
using System.Text.RegularExpressions;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Infrastructure.Stores.Importing;

public sealed partial class SalesCsvMapper(ICsvTableReader reader) : ISalesCsvMapper
{
    private static string Key(string value) => string.Concat(value.Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant().Where(char.IsLetterOrDigit));
    private static readonly IReadOnlyDictionary<string, string[]> Aliases = new Dictionary<string, string[]>
    {
        ["order_number"] = ["order_number", "order id", "order number", "sipariş no", "sipariş numarası"],
        ["line_number"] = ["line_number", "line number", "satır no", "kalem no"],
        ["ordered_at"] = ["ordered_at", "order date", "sipariş tarihi", "tarih"],
        ["customer_code"] = ["customer_code", "customer id", "müşteri kodu", "müşteri no"],
        ["sku"] = ["sku", "stock code", "ürün kodu", "stok kodu"],
        ["product_name"] = ["product_name", "product name", "ürün adı", "ürün"],
        ["quantity"] = ["quantity", "qty", "adet", "miktar"],
        ["unit_price"] = ["unit_price", "unit price", "birim fiyat", "birim fiyatı"],
        ["discount_amount"] = ["discount_amount", "discount", "indirim", "indirim tutarı"],
        ["status"] = ["status", "payment status", "durum", "ödeme durumu"],
        ["refund_amount"] = ["refund_amount", "refund", "iade", "iade tutarı"]
    };
    public CsvInspection Inspect(byte[] bytes, string delimiter)
    {
        var table = reader.Read(bytes, delimiter);
        var suggested = new Dictionary<string, string>();
        foreach (var field in Aliases)
        {
            var matches = table.Headers.Where(h => field.Value.Any(alias => Key(alias) == Key(h))).ToArray();
            if (matches.Length == 1) suggested[field.Key] = matches[0];
        }
        var values = table.Headers.Select((h, i) => new
        {
            Header = h,
            Values = (IReadOnlyList<string>)table.Rows
            .Select(r => r[i].Trim()).Where(v => v.Length is > 0 and <= 80).Distinct(StringComparer.Ordinal).Take(20).ToArray()
        })
            .ToDictionary(x => x.Header, x => x.Values, StringComparer.Ordinal);
        return new(table.Headers, table.Rows.Take(5).Select(r => r.Select(v => v.Length <= 120 ? v : v[..120] + "…").ToArray()).ToArray(), table.Rows.Count, table.Delimiter, suggested, values);
    }
    public ParsedSales Parse(byte[] bytes, CsvMappingDefinition definition, string timeZone)
    {
        CsvMappingPolicy.Validate(definition);
        var table = reader.Read(bytes, definition.Delimiter);
        if (!table.Headers.ToHashSet(StringComparer.Ordinal).SetEquals(definition.ExpectedHeaders))
            throw CsvMappingPolicy.Invalid("Bu eşleme dosyanın başlıklarıyla uyuşmuyor. Dosyayı yeniden inceleyin.");
        var positions = table.Headers.Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i, StringComparer.Ordinal);
        var statuses = new Dictionary<string, string>(definition.StatusMappings, StringComparer.OrdinalIgnoreCase);
        var counters = new Dictionary<string, int>(StringComparer.Ordinal);
        var canonical = new List<string[]>(); var errors = new List<CsvError>(); var count = 0;
        void Error(int row, string field, string message) { count++; if (errors.Count < 50) errors.Add(new(row, field, message)); }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        for (var index = 0; index < table.Rows.Count; index++)
        {
            var source = table.Rows[index];
            var values = CsvMappingPolicy.Fields.Select(field => definition.Columns.TryGetValue(field, out var header) ? source[positions[header]].Trim() : "").ToArray();
            if (definition.GenerateLineNumbers)
            { counters.TryGetValue(values[0], out var current); values[1] = (current + 1).ToString(CultureInfo.InvariantCulture); counters[values[0]] = current + 1; }
            if (definition.AssumeZeroDiscounts) values[8] = "0";
            if (definition.AssumeZeroRefunds) values[10] = "0";
            if (definition.DefaultStatus is not null) values[9] = definition.DefaultStatus;
            else if (statuses.TryGetValue(values[9], out var status)) values[9] = status;
            else Error(index + 2, "status", "Bu satırın durum karşılığı seçilmemiş. Durum eşlemesini veya dosyayı düzeltin.");
            foreach (var i in new[] { 1, 6, 7, 8, 10 })
            {
                if (!TryNumber(values[i], definition.NumberFormat, out var value))
                    Error(index + 2, CsvMappingPolicy.Fields[i], "Sayı seçilen biçime uymuyor; negatif tutar ve ikiden fazla ondalık desteklenmiyor.");
                else values[i] = value.ToString("0.##", CultureInfo.InvariantCulture);
            }
            if (definition.DateFormat != "iso")
            {
                if (!DateTime.TryParseExact(values[2], definition.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    Error(index + 2, "ordered_at", "Tarih seçilen biçime uymuyor.");
                else
                {
                    date = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
                    if (zone.IsAmbiguousTime(date) || zone.IsInvalidTime(date))
                        Error(index + 2, "ordered_at", "Bu yerel saat belirsiz veya geçersiz. Saat dilimi içeren ISO tarih kullanın.");
                    else values[2] = new DateTimeOffset(date, zone.GetUtcOffset(date)).ToString("O", CultureInfo.InvariantCulture);
                }
            }
            canonical.Add(values);
        }
        return count > 0 ? new([], errors, count) : CanonicalSalesValidator.Validate(canonical);
    }
    private static bool TryNumber(string text, string format, out decimal value)
    {
        value = 0;
        return text.Length <= 64 && (format == "tr-TR" ? TurkishNumber() : InvariantNumber()).IsMatch(text) &&
            decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
                CultureInfo.GetCultureInfo(format == "tr-TR" ? "tr-TR" : "en-US"), out value);
    }
    [GeneratedRegex(@"^(?:0|[1-9]\d*|[1-9]\d{0,2}(?:,\d{3})+)(?:\.\d{1,2})?$", RegexOptions.NonBacktracking)]
    private static partial Regex InvariantNumber();
    [GeneratedRegex(@"^(?:0|[1-9]\d*|[1-9]\d{0,2}(?:\.\d{3})+)(?:,\d{1,2})?$", RegexOptions.NonBacktracking)]
    private static partial Regex TurkishNumber();
}
