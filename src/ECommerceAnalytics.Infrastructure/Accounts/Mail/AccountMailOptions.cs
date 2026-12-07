using System.Net.Mail;

namespace ECommerceAnalytics.Infrastructure.Accounts.Mail;

public sealed class AccountMailOptions
{
    public const string Section = "AccountMail";
    public string Provider { get; set; } = "Resend";
    public string ApiBaseUrl { get; set; } = "https://api.resend.com";
    public string? ApiKey { get; set; }
    public string LinkBaseUrl { get; set; } = "http://localhost:8081";
    public string From { get; set; } = "commerce@example.test";
    public bool WorkerEnabled { get; set; } = true;

    public static bool IsValid(AccountMailOptions o, bool local)
    {
        if (!string.Equals(o.Provider, "Resend", StringComparison.Ordinal)) return false;
        if (!Uri.TryCreate(o.LinkBaseUrl, UriKind.Absolute, out var linkUri) || linkUri.UserInfo.Length > 0 ||
            linkUri.Query.Length > 0 || linkUri.Fragment.Length > 0 || linkUri.AbsolutePath != "/" ||
            (linkUri.Scheme != "https" && !(local && linkUri.Scheme == "http" && linkUri.IsLoopback))) return false;
        if (!Uri.TryCreate(o.ApiBaseUrl, UriKind.Absolute, out var apiUri) || apiUri.UserInfo.Length > 0 ||
            apiUri.Query.Length > 0 || apiUri.Fragment.Length > 0 || apiUri.AbsolutePath != "/" ||
            (apiUri.Scheme != "https" && !(local && apiUri.Scheme == "http" && apiUri.IsLoopback))) return false;
        if (string.IsNullOrWhiteSpace(o.From) || o.From.Length > 254 || o.From.Any(char.IsControl) ||
            !MailAddress.TryCreate(o.From, out var from)) return false;
        if (o.WorkerEnabled && (string.IsNullOrWhiteSpace(o.ApiKey) || o.ApiKey.Length is < 10 or > 512 || o.ApiKey.Any(char.IsControl))) return false;
        return local || (linkUri.Scheme == "https" && apiUri.Scheme == "https" && o.WorkerEnabled &&
            !from.Address.EndsWith("@example.test", StringComparison.OrdinalIgnoreCase));
    }
}
