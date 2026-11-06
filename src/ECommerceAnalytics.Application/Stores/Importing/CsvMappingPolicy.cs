namespace ECommerceAnalytics.Application.Stores.Importing;

public static class CsvMappingPolicy
{
    public static readonly string[] Fields = StoreService.CsvHeader.Split(',');
    public static readonly string[] DateFormats = ["iso", "dd.MM.yyyy", "dd.MM.yyyy HH:mm:ss", "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy", "MM/dd/yyyy", "dd/MM/yyyy HH:mm:ss", "MM/dd/yyyy HH:mm:ss"];
    public static bool IsStatus(string? value) => value is "paid" or "pending" or "cancelled";
    public static void Validate(CsvMappingDefinition? d)
    {
        void Require(bool condition, string message) { if (!condition) throw Invalid(message); }
        Require(d is not null, "Sütun eşlemesi gereklidir.");
        if (d is null) return;
        Require(d.Version == 1, "Bu eşleme sürümü desteklenmiyor.");
        Require(d.Delimiter is "comma" or "semicolon", "Virgül veya noktalı virgül ayırıcısını seçin.");
        Require(d.NumberFormat is "invariant" or "tr-TR", "Sayı biçimini seçin.");
        Require(DateFormats.Contains(d.DateFormat), "Tarih biçimi desteklenmiyor.");
        Require(d.ExpectedHeaders is { Count: > 0 and <= 40 } && d.ExpectedHeaders.All(h =>
            !string.IsNullOrWhiteSpace(h) && h.Length <= 80 && h == h.Trim().Normalize() && !h.Any(char.IsControl)) &&
            d.ExpectedHeaders.Distinct(StringComparer.Ordinal).Count() == d.ExpectedHeaders.Count, "Dosya başlıkları geçersiz veya yinelenmiş.");
        Require(d.Columns is { Count: > 0 and <= 11 } && d.Columns.All(x => Fields.Contains(x.Key) &&
            x.Value is not null && d.ExpectedHeaders!.Contains(x.Value)), "Eşleme yalnızca dosyadaki başlıkları ve desteklenen satış alanlarını kullanabilir.");
        if (d.Columns is null) return;
        foreach (var field in new[] { "order_number", "ordered_at", "sku", "product_name", "quantity", "unit_price" })
            Require(d.Columns.ContainsKey(field), $"Zorunlu alan eşlenmedi: {field}.");
        Require(d.GenerateLineNumbers != d.Columns.ContainsKey("line_number"), "Satır numarası sütununu seçin veya otomatik numaralandırmayı onaylayın.");
        Require(d.AssumeZeroDiscounts != d.Columns.ContainsKey("discount_amount"), "İndirim sütununu seçin veya dosyada indirim olmadığını onaylayın.");
        Require(d.AssumeZeroRefunds != d.Columns.ContainsKey("refund_amount"), "İade sütununu seçin veya dosyada iade olmadığını onaylayın.");
        Require(d.DefaultStatus is null || IsStatus(d.DefaultStatus), "Varsayılan sipariş durumu geçersiz.");
        Require(d.Columns.ContainsKey("status") != (d.DefaultStatus is not null), "Durum sütununu seçin veya tüm dosya için durumu açıkça belirtin.");
        Require(d.StatusMappings is { Count: <= 20 } && d.StatusMappings.All(x =>
            !string.IsNullOrWhiteSpace(x.Key) && x.Key.Length <= 80 && x.Key == x.Key.Trim() &&
            !x.Key.Any(char.IsControl) && IsStatus(x.Value)) &&
            d.StatusMappings.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == d.StatusMappings.Count,
            "Durum eşlemesi geçersiz; en fazla 20 farklı durum kabul edilir.");
        Require(!d.Columns.ContainsKey("status") || d.StatusMappings!.Count > 0, "Dosyadaki durumların karşılığını seçin.");
    }
    public static StoreFlowException Invalid(string message) => new(400, "invalid_mapping", message);
}
