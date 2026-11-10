using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Infrastructure.Stores.Importing;

internal static class CsvFormatDetector
{
    private static readonly string[] NumericFields = ["line_number", "quantity", "unit_price", "discount_amount", "refund_amount"];

    public static CsvFormatDetection Detect(CsvTable table, IReadOnlyDictionary<string, string> columns)
    {
        var positions = table.Headers.Select((header, index) => (header, index))
            .ToDictionary(x => x.header, x => x.index, StringComparer.Ordinal);
        var numericPositions = NumericFields.Where(columns.ContainsKey)
            .Select(field => positions[columns[field]]).Distinct().ToArray();
        var numbers = table.Rows.SelectMany(row => numericPositions.Select(index => row[index].Trim()))
            .Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var numberCandidates = numbers.Length == 0 ? [] : new[] { "invariant", "tr-TR" }
            .Where(format => numbers.All(value => CsvValueReader.TryNumber(value, format, out _))).ToArray();
        string? numberFormat = numberCandidates.Length == 1 ? numberCandidates[0] : null;
        if (numberCandidates.Length == 1)
        {
            var decimalSeparator = numberCandidates[0] == "tr-TR" ? ',' : '.';
            var hasPunctuation = numbers.Any(value => value.Contains(',') || value.Contains('.'));
            if (hasPunctuation && !numbers.Any(value => value.Contains(decimalSeparator))) numberFormat = null;
        }
        if (numberCandidates.Length == 2 && numbers.All(value =>
            CsvValueReader.TryNumber(value, "invariant", out var first) &&
            CsvValueReader.TryNumber(value, "tr-TR", out var second) && first == second))
            numberFormat = "invariant";

        var dates = columns.TryGetValue("ordered_at", out var dateHeader)
            ? table.Rows.Select(row => row[positions[dateHeader]].Trim()).Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).ToArray()
            : [];
        var dateCandidates = dates.Length == 0 ? [] : CsvMappingPolicy.DateFormats
            .Where(format => dates.All(value => CsvValueReader.MatchesDate(value, format))).ToArray();
        var dateFormat = dateCandidates.Length == 1 ? dateCandidates[0] : null;
        // İlk birkaç satıra bakarak karar verme; dosyanın sonundaki farklı biçim de seçimi etkiler.
        return new(numberCandidates, dateCandidates, numberFormat, dateFormat);
    }
}
