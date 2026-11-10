using System.Text;
using CsvHelper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Infrastructure.Stores.Importing;

public sealed class CsvTableReader : ICsvTableReader
{
    public CsvTable Read(byte[] bytes, string delimiter, bool normalizeHeaders = true)
    {
        if (bytes.Length is 0 or > StoreService.MaxBytes)
            throw new StoreFlowException(413, "file_size", "CSV boş olamaz ve en fazla 2 MB olabilir.");
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            if (delimiter == "auto")
            {
                var candidates = new List<string>();
                foreach (var candidate in new[] { "comma", "semicolon" })
                {
                    try
                    {
                        using var probe = CsvReader.Create(new StringReader(text), Options(candidate));
                        probe.ReadHeader();
                        if (probe.Headers.Count is > 1 and <= 40) candidates.Add(candidate);
                    }
                    catch (CsvFormatException) { }
                }
                if (candidates.Count != 1) throw Invalid("Dosya ayırıcısını virgül veya noktalı virgül olarak seçin.");
                delimiter = candidates[0];
            }
            using var reader = CsvReader.Create(new StringReader(text), Options(delimiter));
            reader.ReadHeader();
            var headers = reader.Headers.Select(x => normalizeHeaders ? x.Trim().Normalize(NormalizationForm.FormC) : x).ToArray();
            if (headers.Length is < 1 or > 40 || headers.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 80 || x.Any(char.IsControl)) || headers.Distinct(StringComparer.Ordinal).Count() != headers.Length)
                throw Invalid("Başlıklar boş veya yinelenmiş olamaz; en fazla 40 sütun ve başlık başına 80 karakter kabul edilir.");
            var rows = new List<string[]>();
            while (reader.Read())
            {
                if (rows.Count >= StoreService.MaxRows) throw Invalid("En fazla 10.000 satış satırı kabul edilir.");
                if (reader.FieldCount != headers.Length) throw Invalid($"Satır {rows.Count + 2}: Alan sayısı başlıklarla uyuşmuyor.");
                rows.Add(Enumerable.Range(0, headers.Length).Select(i => reader.GetString(i)).ToArray());
            }
            if (rows.Count == 0) throw Invalid("En az bir satış satırı gereklidir.");
            return new(headers, rows, delimiter);
        }
        catch (Exception ex) when (ex is DecoderFallbackException or CsvFormatException)
        { throw Invalid("UTF-8 CSV okunamadı. Kodlamayı, tırnakları ve alan uzunluklarını kontrol edin."); }
    }
    private static CsvReaderOptions Options(string delimiter) => new()
    {
        Separator = delimiter switch { "comma" => ',', "semicolon" => ';', _ => throw Invalid("Geçersiz dosya ayırıcısı.") },
        MaxRecordSize = 16384,
        IncludeValuesInExceptions = false,
        MalformedData = CsvMalformedDataHandling.Throw
    };
    private static StoreFlowException Invalid(string message) => new(422, "invalid_csv", message);
}
