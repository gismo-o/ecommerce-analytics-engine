using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public static partial class ShopifySecurity
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}\\.myshopify\\.com$", RegexOptions.CultureInvariant)]
    private static partial Regex ShopPattern();
    public static string Shop(string? input)
    {
        var value = input?.Trim().ToLowerInvariant() ?? "";
        if (value.StartsWith("https://", StringComparison.Ordinal)) value = value[8..].TrimEnd('/');
        if (!ShopPattern().IsMatch(value) || value.Length>253)
            throw new StoreFlowException(400,"invalid_shop","Mağazanın ornek.myshopify.com adresini yaz. Özel alan adı veya yönetim bağlantısı kullanma.");
        return value;
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static bool SameHash(string expected, string input) => CryptographicOperations.FixedTimeEquals(
        Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(Hash(input)));
    public static string Encode(string value) => Uri.EscapeDataString(value).Replace("~", "%7E", StringComparison.Ordinal).Replace("%2A", "*", StringComparison.Ordinal);
    public static bool ValidCallback(IReadOnlyDictionary<string,string> query, string secret, DateTimeOffset now)
    {
        if (query.Count is <5 or >12 || query.Any(x=>x.Key.Length>64 || x.Value.Length>4096 || x.Key.Any(char.IsControl) || x.Value.Any(char.IsControl))) return false;
        if (!query.TryGetValue("hmac",out var signature) || signature.Length!=64
            || !query.TryGetValue("timestamp",out var timestamp)
            || !long.TryParse(timestamp,NumberStyles.None,CultureInfo.InvariantCulture,out var seconds)
            || Math.Abs(now.ToUnixTimeSeconds()-(double)seconds)>90) return false;
        byte[] received;
        try { received=Convert.FromHexString(signature); } catch (FormatException) { return false; }
        var message=string.Join('&',query.Where(x=>x.Key is not ("hmac" or "signature")).OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(x=>Encode(x.Key)+"="+Encode(x.Value)));
        var expected=HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),Encoding.UTF8.GetBytes(message));
        return CryptographicOperations.FixedTimeEquals(received,expected);
    }
    public static StoreFlowException InvalidCallback() => new(400,"shopify_callback","Bağlantı doğrulanamadı veya süresi doldu. Uygulamadan yeniden başlat.");
    public static StoreFlowException Reconnect() => new(409,"shopify_reconnect","Shopify erişimini yeniden onaylaman gerekiyor. Mağazanı tekrar bağla.");
    public static StoreFlowException Unavailable() => new(503,"shopify_unavailable","Shopify'a şu anda ulaşılamadı. Biraz sonra tekrar dene.");
    public static StoreFlowException InvalidResponse() => new(502,"shopify_response","Shopify yanıtı doğrulanamadı. Bağlantıyı tekrar dene.");
}
