using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

namespace ECommerceAnalytics.UnitTests.Analytics.Customers.Cohorts;

public sealed class CohortQueryValidatorTests
{
    private static readonly TimeProvider Clock = new FixedTimeProvider(
        new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Exactly_24_months_are_allowed()
    {
        var errors = CohortQueryValidator.GetErrors(
            new CohortQuery(
                new DateOnly(2024, 10, 1),
                new DateOnly(2026, 10, 1),
                new DateOnly(2026, 10, 1)),
            Clock);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(2026, 1, 2, 2026, 3, 1, 2026, 4, 1, "cohortStart")]
    [InlineData(2026, 1, 1, 2026, 3, 2, 2026, 4, 1, "cohortEnd")]
    [InlineData(2026, 1, 1, 2026, 3, 1, 2026, 4, 2, "observationEnd")]
    [InlineData(2026, 3, 1, 2026, 3, 1, 2026, 4, 1, "cohortEnd")]
    [InlineData(2026, 4, 1, 2026, 3, 1, 2026, 4, 1, "cohortEnd")]
    [InlineData(2026, 1, 1, 2026, 5, 1, 2026, 4, 1, "observationEnd")]
    [InlineData(2024, 9, 1, 2026, 3, 1, 2026, 10, 1, "observationEnd")]
    [InlineData(2026, 1, 1, 2026, 3, 1, 2026, 11, 1, "observationEnd")]
    public void Invalid_dates_are_rejected(
        int sy, int sm, int sd,
        int ey, int em, int ed,
        int oy, int om, int od,
        string errorKey)
    {
        var errors = CohortQueryValidator.GetErrors(
            new CohortQuery(
                new DateOnly(sy, sm, sd),
                new DateOnly(ey, em, ed),
                new DateOnly(oy, om, od)),
            Clock);

        Assert.Contains(errorKey, errors.Keys);
    }

    [Fact]
    public void Current_month_uses_Istanbul_instead_of_UTC()
    {
        // UTC'de 30 Eylül, İstanbul'da 1 Ekim.
        var clock = new FixedTimeProvider(
            new DateTimeOffset(2026, 9, 30, 21, 30, 0, TimeSpan.Zero));

        var errors = CohortQueryValidator.GetErrors(
            new CohortQuery(
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 3, 1),
                new DateOnly(2026, 10, 1)),
            clock);

        Assert.Empty(errors);
    }

    [Fact]
    public void Current_partial_month_cannot_be_observed()
    {
        var query = new CohortQuery(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 3, 1),
            new DateOnly(2026, 11, 1));

        Assert.Throws<ArgumentException>(() =>
            CohortQueryValidator.Validate(query, Clock));
    }

    private sealed class FixedTimeProvider(
        DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}