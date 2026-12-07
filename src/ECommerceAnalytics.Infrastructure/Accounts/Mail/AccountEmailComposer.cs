using System.Net;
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
        var subject = confirm ? "Commerce Analytics — E-postanı doğrula" : "Commerce Analytics — Parolanı yenile";
        var actionText = confirm ? "E-posta adresini doğrulamak" : "Yeni parola belirlemek";
        var buttonText = confirm ? "E-postamı doğrula" : "Parolamı yenile";
        var validity = confirm ? "24 saat" : "30 dakika";
        var textBody = $"{actionText} için bağlantıyı aç ve işlemi onayla:\n\n{link}\n\n" +
            $"Bağlantı {validity} geçerlidir ve yalnızca bir kez kullanılabilir.\n" +
            "Bu işlemi sen başlatmadıysan bu e-postayı dikkate alma. Parolan bu e-postada bulunmaz.";
        var encodedLink = WebUtility.HtmlEncode(link);
        var htmlBody = $"""
            <!DOCTYPE html>
            <html lang="tr">
            <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; color: #1f2937; line-height: 1.6; max-width: 560px; margin: 0 auto; padding: 24px;">
              <h2 style="margin: 0 0 16px; font-size: 20px; color: #111827;">Commerce Analytics</h2>
              <p>{actionText} için aşağıdaki düğmeye tıkla ve açılan ekranda işlemi onayla:</p>
              <p style="margin: 24px 0;">
                <a href="{encodedLink}" style="display: inline-block; background-color: #111827; color: #ffffff; text-decoration: none; padding: 12px 20px; border-radius: 6px; font-weight: 600;">{buttonText}</a>
              </p>
              <p style="font-size: 13px; color: #4b5563;">Düğme çalışmıyorsa bağlantıyı tarayıcına yapıştır:<br/><a href="{encodedLink}" style="color: #2563eb; word-break: break-all;">{encodedLink}</a></p>
              <p style="font-size: 13px; color: #6b7280; margin-top: 24px;">Bağlantı {validity} geçerlidir ve yalnızca bir kez kullanılabilir. Bu işlemi sen başlatmadıysan bu e-postayı dikkate alma. Parolan bu e-postada bulunmaz.</p>
            </body>
            </html>
            """;
        return new(email, subject, textBody, htmlBody);
    }

    public TransactionalEmail PasswordChanged(string email)
    {
        const string textBody = "Hesabının parolası güncellendi ve önceki oturumlar sonlandırıldı.\n" +
            "Bu işlemi sen yapmadıysan uygulamadaki parola kurtarma akışını kullanarak hesabını koru.";
        const string htmlBody = """
            <!DOCTYPE html>
            <html lang="tr">
            <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; color: #1f2937; line-height: 1.6; max-width: 560px; margin: 0 auto; padding: 24px;">
              <h2 style="margin: 0 0 16px; font-size: 20px; color: #111827;">Commerce Analytics</h2>
              <p>Hesabının parolası güncellendi ve önceki oturumlar sonlandırıldı.</p>
              <p style="font-size: 13px; color: #6b7280;">Bu işlemi sen yapmadıysan uygulamadaki parola kurtarma akışını kullanarak hesabını koru.</p>
            </body>
            </html>
            """;
        return new(email, "Commerce Analytics — Parolan güncellendi", textBody, htmlBody);
    }
}
