using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Accounts;

public sealed class ConfirmationTokenOptions : DataProtectionTokenProviderOptions
{
    public ConfirmationTokenOptions() { Name = "Commerce.EmailConfirmation.v1"; TokenLifespan = TimeSpan.FromHours(24); }
}
public sealed class RecoveryTokenOptions : DataProtectionTokenProviderOptions
{
    public RecoveryTokenOptions() { Name = "Commerce.PasswordRecovery.v1"; TokenLifespan = TimeSpan.FromMinutes(30); }
}
public sealed class ConfirmationTokenProvider(IDataProtectionProvider protection,
    IOptions<ConfirmationTokenOptions> options, ILogger<DataProtectorTokenProvider<StoreUser>> logger)
    : DataProtectorTokenProvider<StoreUser>(protection, options, logger);
public sealed class RecoveryTokenProvider(IDataProtectionProvider protection,
    IOptions<RecoveryTokenOptions> options, ILogger<DataProtectorTokenProvider<StoreUser>> logger)
    : DataProtectorTokenProvider<StoreUser>(protection, options, logger);
