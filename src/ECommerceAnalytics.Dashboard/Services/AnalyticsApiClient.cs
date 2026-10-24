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

    public async Task<SalesResponseDto<ProductRankingDto>> GetProductsAsync(
        DateOnly start,
        DateOnly end,
        string metric,
        int limit,
        string? categoryCode,
        CancellationToken cancellationToken)
    {
        var query = CreateSalesQuery(
            start,
            end,
            metric,
            limit,
            categoryCode);

        return await httpClient
            .GetFromJsonAsync<SalesResponseDto<ProductRankingDto>>(
                $"api/analytics/products/ranking?{query}",
                cancellationToken)
            ?? throw new InvalidOperationException("API boş yanıt döndürdü.");
    }

    public async Task<SalesResponseDto<CategoryPerformanceDto>> GetCategoriesAsync(
        DateOnly start,
        DateOnly end,
        string metric,
        int limit,
        string? categoryCode,
        CancellationToken cancellationToken)
    {
        var query = CreateSalesQuery(
            start,
            end,
            metric,
            limit,
            categoryCode);

        return await httpClient
            .GetFromJsonAsync<SalesResponseDto<CategoryPerformanceDto>>(
                $"api/analytics/categories/performance?{query}",
                cancellationToken)
            ?? throw new InvalidOperationException("API boş yanıt döndürdü.");
    }

    public async Task<RfmResponseDto> GetRfmAsync(
        DateOnly analysisDate,
        DateOnly? startDate,
        int limit,
        CancellationToken cancellationToken)
    {
        var query =
            "analysisDate=" +
            analysisDate.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture) +
            "&limit=" +
            limit.ToString(CultureInfo.InvariantCulture);

        if (startDate.HasValue)
        {
            query += "&startDate=" +
                startDate.Value.ToString(
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture);
        }

        return await httpClient.GetFromJsonAsync<RfmResponseDto>(
            $"api/analytics/customers/rfm?{query}",
            cancellationToken)
            ?? throw new InvalidOperationException("API boş yanıt döndürdü.");
    }

    public async Task<CohortResponseDto> GetCohortsAsync(
        DateOnly cohortStart,
        DateOnly cohortEnd,
        DateOnly observationEnd,
        CancellationToken cancellationToken)
    {
        var query =
            "cohortStart=" +
            cohortStart.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture) +
            "&cohortEnd=" +
            cohortEnd.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture) +
            "&observationEnd=" +
            observationEnd.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture);

        return await httpClient.GetFromJsonAsync<CohortResponseDto>(
            $"api/analytics/customers/cohorts?{query}",
            cancellationToken)
            ?? throw new InvalidOperationException("API boş yanıt döndürdü.");
    }

    private static string CreateDateQuery(
        DateOnly start,
        DateOnly end)
    {
        return
            "startDate=" +
            start.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture) +
            "&endDate=" +
            end.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture);
    }

    private static string CreateSalesQuery(
        DateOnly start,
        DateOnly end,
        string metric,
        int limit,
        string? categoryCode)
    {
        var query = CreateDateQuery(start, end)
            + "&metric=" + Uri.EscapeDataString(metric)
            + "&limit=" + limit.ToString(CultureInfo.InvariantCulture);

        if (!string.IsNullOrEmpty(categoryCode))
        {
            query += "&categoryCode=" +
                Uri.EscapeDataString(categoryCode);
        }

        return query;
    }
}