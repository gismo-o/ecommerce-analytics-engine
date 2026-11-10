using ECommerceAnalytics.Application.Accounts;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ECommerceAnalytics.Infrastructure.Accounts.Mail;

public sealed class SmtpEmailTransport(IOptions<AccountMailOptions> options) : ITransactionalEmailTransport
{
    public async Task SendAsync(Guid messageId, TransactionalEmail email, CancellationToken ct)
    {
        var o = options.Value;
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(o.From)); message.To.Add(MailboxAddress.Parse(email.Recipient));
        message.Subject = email.Subject; message.MessageId = $"{messageId:N}@{o.From[(o.From.LastIndexOf('@') + 1)..]}";
        message.Body = new TextPart("plain") { Text = email.TextBody };
        using var client = new SmtpClient { Timeout = 20_000 };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var tls = o.Tls switch { "StartTls" => SecureSocketOptions.StartTls, "SslOnConnect" => SecureSocketOptions.SslOnConnect, _ => SecureSocketOptions.None };
        await client.ConnectAsync(o.Host, o.Port, tls, deadline.Token);
        if (!string.IsNullOrEmpty(o.Username)) await client.AuthenticateAsync(o.Username, o.Password!, deadline.Token);
        await client.SendAsync(message, deadline.Token);
        await client.DisconnectAsync(true, deadline.Token);
    }
}
