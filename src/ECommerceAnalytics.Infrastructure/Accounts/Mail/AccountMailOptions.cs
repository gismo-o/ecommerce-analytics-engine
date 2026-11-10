using System.Net.Mail;

namespace ECommerceAnalytics.Infrastructure.Accounts.Mail;

public sealed class AccountMailOptions
{
    public const string Section = "AccountMail";
    public string LinkBaseUrl { get; set; } = "http://localhost:8081";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public string Tls { get; set; } = "None";
    public string From { get; set; } = "commerce@example.test";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool WorkerEnabled { get; set; } = true;

    public static bool IsValid(AccountMailOptions o, bool local)
    {
        if (!Uri.TryCreate(o.LinkBaseUrl, UriKind.Absolute, out var u) || u.UserInfo.Length > 0 ||
            u.Query.Length > 0 || u.Fragment.Length > 0 || u.AbsolutePath != "/" ||
            (u.Scheme != "https" && !(local && u.Scheme == "http" && u.IsLoopback))) return false;
        if (string.IsNullOrWhiteSpace(o.Host) || o.Host.Length > 253 || o.Host.Any(char.IsControl) ||
            o.Port is < 1 or > 65535 || !MailAddress.TryCreate(o.From, out var from) || from.Address != o.From) return false;
        if (o.Tls is not ("StartTls" or "SslOnConnect" or "None")) return false;
        if (!string.IsNullOrEmpty(o.Username) && string.IsNullOrEmpty(o.Password)) return false;
        if (o.Tls == "None" && !(local && o.Host is "localhost" or "127.0.0.1" or "::1")) return false;
        return local || (u.Scheme == "https" && o.Tls != "None" && o.WorkerEnabled && !o.From.EndsWith("@example.test", StringComparison.OrdinalIgnoreCase));
    }
}
