namespace ECommerceAnalytics.Infrastructure.Billing;

public sealed class PaddleOptions
{
    public const string Section = "Paddle";
    public bool Enabled { get; set; }
    public string WebhookSecret { get; set; } = "";
    public string ProPriceId { get; set; } = "";
    public string BusinessPriceId { get; set; } = "";
    public string ProCheckoutUrl { get; set; } = "";
    public string BusinessCheckoutUrl { get; set; } = "";
}
