namespace ECommerceAnalytics.DataGenerator;

public static class GenerationSettings
{
    public const string GeneratorVersion = "v1";

    public const int Seed = 42;

    public const int BatchSize = 2_000;

    public const string RequiredDatabase =
        "ecommerce_analytics_benchmark";

    public static readonly DateTime StartUtc =
        new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static readonly DateTime EndUtc =
        new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
}