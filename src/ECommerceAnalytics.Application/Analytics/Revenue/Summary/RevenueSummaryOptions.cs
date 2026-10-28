namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public sealed class RevenueSummaryOptions
{
    public const string SectionName = "RevenueSummary";

    public TimeSpan MaxSnapshotAge { get; set; } = TimeSpan.FromMinutes(15);
}
