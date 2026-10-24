using ECommerceAnalytics.Application.Analytics.Customers.Rfm;

namespace ECommerceAnalytics.UnitTests.Analytics.Customers.Rfm;

public sealed class RfmScorerTests
{
    [Theory]
    [InlineData(1, 5)]
    [InlineData(30, 5)]
    [InlineData(31, 4)]
    [InlineData(60, 4)]
    [InlineData(61, 3)]
    [InlineData(90, 3)]
    [InlineData(91, 2)]
    [InlineData(180, 2)]
    [InlineData(181, 1)]
    public void Recency_boundaries_are_correct(int days, int expected)
    {
        var result = RfmScorer.Score(
            new RfmMetrics(1, "TEST", days, 1, 0m));

        Assert.Equal(expected, result.RecencyScore);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(5, 3)]
    [InlineData(6, 4)]
    [InlineData(9, 4)]
    [InlineData(10, 5)]
    public void Frequency_boundaries_are_correct(long count, int expected)
    {
        var result = RfmScorer.Score(
            new RfmMetrics(1, "TEST", 1, count, 0m));

        Assert.Equal(expected, result.FrequencyScore);
    }

    [Theory]
    [InlineData("0", 1)]
    [InlineData("99.99", 1)]
    [InlineData("100", 2)]
    [InlineData("499.99", 2)]
    [InlineData("500", 3)]
    [InlineData("999.99", 3)]
    [InlineData("1000", 4)]
    [InlineData("4999.99", 4)]
    [InlineData("5000", 5)]
    public void Monetary_boundaries_are_correct(string value, int expected)
    {
        var monetary = decimal.Parse(
            value,
            System.Globalization.CultureInfo.InvariantCulture);

        var result = RfmScorer.Score(
            new RfmMetrics(1, "TEST", 1, 1, monetary));

        Assert.Equal(expected, result.MonetaryScore);
    }

    [Theory]
    [InlineData(30, 6, 1000, "544", "champions")]
    [InlineData(60, 6, 1000, "444", "champions")]
    [InlineData(61, 4, 100, "332", "loyal")]
    [InlineData(10, 1, 100, "512", "new_customers")]
    [InlineData(59, 2, 375, "422", "promising")]
    [InlineData(100, 4, 100, "232", "at_risk")]
    [InlineData(200, 1, 0, "111", "hibernating")]
    [InlineData(70, 1, 0, "311", "needs_attention")]
    public void Segment_priority_and_code_are_correct(
        int days,
        long frequency,
        int monetary,
        string code,
        string segment)
    {
        var result = RfmScorer.Score(
            new RfmMetrics(1, "TEST", days, frequency, monetary));

        Assert.Equal(code, result.RfmCode);
        Assert.Equal(segment, result.Segment);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, -1)]
    public void Invalid_metrics_are_rejected(
        int days,
        long frequency,
        int monetary)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RfmScorer.Score(
                new RfmMetrics(1, "TEST", days, frequency, monetary)));
    }
}