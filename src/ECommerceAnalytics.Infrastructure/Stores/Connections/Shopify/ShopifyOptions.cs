namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyOptions
{
    public const string Section = "Shopify";
    public const string ApiVersion = "2026-10";
    public const string Scope = "read_orders";
    public bool Enabled { get; set; }
    public bool WebhooksEnabled { get; set; }
    public bool PrivacyEnabled { get; set; }
    public bool PrivacyWorkerEnabled { get; set; } = true;
    public string PrivacyHashKey { get; set; } = "";
    public static bool ValidPrivacyKey(string key) => key.Length is >=32 and <=512 && !key.Any(char.IsControl);
    public bool MaintenanceEnabled { get; set; } = true;
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string CallbackUrl { get; set; } = "";
    public static bool IsValid(ShopifyOptions o, bool local)
    {
        if (!local && !o.MaintenanceEnabled) return false;
        var credentials=o.ClientId.Length is >=16 and <=128 && o.ClientId.All(char.IsAsciiLetterOrDigit)
            && o.ClientSecret.Length is >=32 and <=512 && !o.ClientSecret.Any(char.IsControl);
        if (o.PrivacyEnabled && (!ValidPrivacyKey(o.PrivacyHashKey) || !o.PrivacyWorkerEnabled && !local || !credentials)) return false;
        if (!o.Enabled) return !o.WebhooksEnabled;
        return credentials && Uri.TryCreate(o.CallbackUrl, UriKind.Absolute, out var uri)
            && uri.UserInfo.Length==0 && uri.Query.Length==0 && uri.Fragment.Length==0
            && uri.AbsolutePath=="/api/integrations/shopify/callback"
            && (uri.Scheme=="https" || (local && uri.Scheme=="http" && uri.IsLoopback));
    }
}

