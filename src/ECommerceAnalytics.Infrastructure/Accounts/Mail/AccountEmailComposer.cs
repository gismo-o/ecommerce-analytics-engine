using System.Text;
using ECommerceAnalytics.Application.Accounts;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Accounts.Mail;

public sealed class AccountEmailComposer(IOptions<AccountMailOptions> options)
{
    public TransactionalEmail Action(string kind, string userId, string email, string identityToken)
    {
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(identityToken));
        var origin = new Uri(options.Value.LinkBaseUrl).GetLeftPart(UriPartial.Authority);
        var link = $"{origin}/#account/{kind}?userId={Uri.EscapeDataString(userId)}&code={code}";
        var confirm = kind == "confirm";
        return new(email, confirm ? "Commerce Analytics — E-postanı doğrula" : "Commerce Analytics — Parolanı yenile",
            $"{(confirm ? "E-posta adresini doğrulamak" : "Yeni parola belirlemek")} için bağlantıyı aç ve işlemi onayla:\n\n{link}\n\n" +
            $"Bağlantı {(confirm ? "24 saat" : "30 dakika")} geçerlidir ve yalnızca bir kez kullanılabilir.\n" +
            "Bu işlemi sen başlatmadıysan bu e-postayı dikkate alma. Parolan bu e-postada bulunmaz.");
    }
    public TransactionalEmail PasswordChanged(string email) => new(email, "Commerce Analytics — Parolan güncellendi",
        "Hesabının parolası güncellendi ve önceki oturumlar sonlandırıldı.\n" +
        "Bu işlemi sen yapmadıysan uygulamadaki parola kurtarma akışını kullanarak hesabını koru.");
}
