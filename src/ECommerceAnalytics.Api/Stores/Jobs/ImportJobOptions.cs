namespace ECommerceAnalytics.Api.Stores.Jobs;

public sealed class ImportJobOptions
{
    public const string Section = "StoreImportJobs";
    public bool WorkerEnabled { get; set; } = true;
}
