namespace ECommerceAnalytics.DataGenerator;

public sealed record DatasetProfile(
    string Name,
    int CustomerCount,
    int CategoryCount,
    int ProductCount,
    int OrderCount)
{
    public static DatasetProfile FromName(string name)
    {
        return name.ToLowerInvariant() switch
        {
            "small" => new(
                "small",
                CustomerCount: 1_000,
                CategoryCount: 10,
                ProductCount: 100,
                OrderCount: 10_000),

            "medium" => new(
                "medium",
                CustomerCount: 10_000,
                CategoryCount: 20,
                ProductCount: 1_000,
                OrderCount: 100_000),

            "large" => new(
                "large",
                CustomerCount: 100_000,
                CategoryCount: 50,
                ProductCount: 10_000,
                OrderCount: 1_000_000),

            _ => throw new ArgumentException(
                "Profil small, medium veya large olmalıdır.",
                nameof(name))
        };
    }
}