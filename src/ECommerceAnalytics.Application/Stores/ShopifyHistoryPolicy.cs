namespace ECommerceAnalytics.Application.Stores;

public static class ShopifyHistoryPolicy
{
    // Bellekte hesaplanan beta raporları kaynak tüketimini sınırsız büyütemez.
    public const int MaxRows = 100_000;
    public const int MaxDays = 1_826;
    public const string LimitMessage = "Kaydedilen geçmiş bu sürümün 100.000 satır veya beş yıllık rapor sınırına ulaştı. Eski satışlar silinmedi; son başarılı raporun korundu. Destek ile görüş.";
}
