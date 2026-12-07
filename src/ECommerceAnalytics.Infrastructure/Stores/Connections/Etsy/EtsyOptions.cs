namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Etsy;

public sealed class EtsyOptions
{
    public const string Section = "Etsy";
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://openapi.etsy.com/v3/application";
}
