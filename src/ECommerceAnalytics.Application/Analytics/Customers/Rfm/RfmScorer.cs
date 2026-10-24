namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public static class RfmScorer
{
    public const string Version = "fixed-v1";

    public static RfmCustomerItem Score(RfmMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        if (metrics.RecencyDays < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(metrics),
                "RecencyDays en az 1 olmalıdır.");
        }

        if (metrics.Frequency < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(metrics),
                "Frequency en az 1 olmalıdır.");
        }

        if (metrics.Monetary < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(metrics),
                "Monetary negatif olamaz.");
        }

        var r = metrics.RecencyDays switch
        {
            <= 30 => 5,
            <= 60 => 4,
            <= 90 => 3,
            <= 180 => 2,
            _ => 1
        };

        var f = metrics.Frequency switch
        {
            1 => 1,
            <= 3 => 2,
            <= 5 => 3,
            <= 9 => 4,
            _ => 5
        };

        var m = metrics.Monetary switch
        {
            < 100m => 1,
            < 500m => 2,
            < 1000m => 3,
            < 5000m => 4,
            _ => 5
        };

        var segment = (r, f, m) switch
        {
            ( >= 4, >= 4, >= 4) => "champions",
            ( >= 3, >= 3, _) => "loyal",
            (5, 1, _) => "new_customers",
            ( >= 4, <= 2, _) => "promising",
            ( <= 2, >= 3, _) => "at_risk",
            ( <= 2, _, _) => "hibernating",
            _ => "needs_attention"
        };

        // Skorlar 1–5 olduğu için kod kültürden bağımsız oluşturulur.
        var rfmCode = new string(
        [
            (char)('0' + r),
            (char)('0' + f),
            (char)('0' + m)
        ]);

        return new RfmCustomerItem(
            metrics.CustomerId,
            metrics.CustomerCode,
            metrics.RecencyDays,
            metrics.Frequency,
            metrics.Monetary,
            r,
            f,
            m,
            rfmCode,
            segment);
    }
}