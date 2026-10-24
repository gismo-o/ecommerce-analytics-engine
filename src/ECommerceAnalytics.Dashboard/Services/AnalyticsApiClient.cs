using System.Globalization;
using System.Net.Http.Json;
using ECommerceAnalytics.Dashboard.Models;

namespace ECommerceAnalytics.Dashboard.Services;

public sealed class AnalyticsApiClient(HttpClient httpClient)
{
    public async Task<RevenueResponseDto> GetRevenueAsync(
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken)
    {
        var query = CreateDateQuery(start, end);

        return await httpClient.GetFromJsonAsync<RevenueResponseDto>(
            $"api/analytics/revenue?{query}&interval=daily",
            cancellationToken)
            ?? throw new InvalidOperationException("API boş yanıt döndürdü.");
    }

    public async Task<RevenueTrendResponseDto> GetTrendsAsync(
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken)
    {
        var query = CreateDateQuery(start, end);

        return await httpClient.GetFromJsonAsync<RevenueTrendResponseDto>(
            $"api/analytics/revenue/trends?{query}&windowDays=7",
            cancellationToken)
            ?? throw new InvalidOperationException("API boş yanıt döndürdü.");
    }

    private static string CreateDateQuery(DateOnly start, DateOnly end)
    {
        return
            $"startDate={start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" +
            $"&endDate={end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
    }
}