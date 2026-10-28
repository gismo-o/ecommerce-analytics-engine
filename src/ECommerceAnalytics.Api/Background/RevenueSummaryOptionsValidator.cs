using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Background;

public sealed class RevenueSummaryOptionsValidator : IValidateOptions<RevenueSummaryOptions>
{
    public ValidateOptionsResult Validate(string? name, RevenueSummaryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        if (options.MaxSnapshotAge <= TimeSpan.Zero)
        {
            errors.Add("RevenueSummary:MaxSnapshotAge must be positive.");
        }
        if (!IsSupportedTimer(options.RefreshInterval))
        {
            errors.Add("RevenueSummary:RefreshInterval must be positive and at most 4294967294 milliseconds.");
        }
        if (!IsSupportedTimer(options.RefreshTimeout))
        {
            errors.Add("RevenueSummary:RefreshTimeout must be positive and at most 4294967294 milliseconds.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }

    private static bool IsSupportedTimer(TimeSpan duration) =>
        duration > TimeSpan.Zero && duration.TotalMilliseconds <= uint.MaxValue - 1d;
}
