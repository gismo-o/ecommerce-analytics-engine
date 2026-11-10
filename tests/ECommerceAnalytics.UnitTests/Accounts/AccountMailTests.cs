using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Accounts;

public sealed class AccountMailTests
{
    [Theory]
    [InlineData("person@example.com", true)]
    [InlineData("not-an-email", false)]
    [InlineData("Somebody <person@example.com>", false)]
    public void Email_input_is_a_plain_mailbox(string value, bool expected) => Assert.Equal(expected, AccountRecoveryService.ValidEmail(value));
    [Fact]
    public void Production_requires_secure_links_and_mail_transport()
    {
        var o = new AccountMailOptions(); Assert.True(AccountMailOptions.IsValid(o, true)); Assert.False(AccountMailOptions.IsValid(o, false));
        o.LinkBaseUrl = "https://app.example.com"; o.Host = "smtp.example.com"; o.Port = 587; o.Tls = "StartTls"; o.From = "accounts@example.com";
        Assert.True(AccountMailOptions.IsValid(o, false));
        o.LinkBaseUrl = "https://app.example.com/redirect"; Assert.False(AccountMailOptions.IsValid(o, false));
        o.LinkBaseUrl = "https://user:password@app.example.com"; Assert.False(AccountMailOptions.IsValid(o, false));
        o.LinkBaseUrl = "https://app.example.com"; o.Tls = "None"; Assert.False(AccountMailOptions.IsValid(o, false));
    }
    [Fact]
    public void Account_secret_is_in_fragment_and_not_query_or_untrusted_host_input()
    {
        var composer = new AccountEmailComposer(Options.Create(new AccountMailOptions { LinkBaseUrl = "https://app.example.com" }));
        var message = composer.Action("reset", "user-1", "person@example.com", "secret/+token=");
        var link = message.TextBody.Split('\n').Single(l => l.StartsWith("https://")); var uri = new Uri(link);
        Assert.Equal("app.example.com", uri.Host); Assert.Empty(uri.Query); Assert.StartsWith("#account/reset?userId=user-1&code=", uri.Fragment);
        Assert.DoesNotContain("secret/+token=", link); Assert.DoesNotContain("person@example.com", link);
    }
}
