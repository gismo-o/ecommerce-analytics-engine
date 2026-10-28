namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public sealed class RevenueSummaryOptions
{
    public const string SectionName = "RevenueSummary";

    public bool RefreshEnabled { get; set; }
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan MaxSnapshotAge { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan RefreshTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
