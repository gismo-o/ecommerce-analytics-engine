namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;

public sealed class TrendyolOptions
{
    public const string Section = "Trendyol";
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://apigw.trendyol.com";
}
