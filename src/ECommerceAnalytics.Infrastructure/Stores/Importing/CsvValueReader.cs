using System.Globalization;
using System.Text.RegularExpressions;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Infrastructure.Stores.Importing;

internal static partial class CsvValueReader
{
    public static bool TryNumber(string text, string format, out decimal value)
    {
        value = 0;
        return text.Length <= 64 && (format == "tr-TR" ? TurkishNumber() : InvariantNumber()).IsMatch(text) &&
            decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
                CultureInfo.GetCultureInfo(format == "tr-TR" ? "tr-TR" : "en-US"), out value);
    }

    public static bool MatchesDate(string text, string format) => format == "iso"
        ? CanonicalSalesValidator.TryTimestamp(text, out _)
        : DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    [GeneratedRegex(@"^(?:0|[1-9]\d*|[1-9]\d{0,2}(?:,\d{3})+)(?:\.\d{1,2})?$", RegexOptions.NonBacktracking)]
    private static partial Regex InvariantNumber();
    [GeneratedRegex(@"^(?:0|[1-9]\d*|[1-9]\d{0,2}(?:\.\d{3})+)(?:,\d{1,2})?$", RegexOptions.NonBacktracking)]
    private static partial Regex TurkishNumber();
}
