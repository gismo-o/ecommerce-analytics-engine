using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Etsy;

public interface IEtsyGateway
{
    Task VerifyCredentialsAsync(string shopId, string apiKey, string accessToken, CancellationToken ct);
    Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string shopId, string apiKey, string accessToken, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct);
}

public sealed class EtsyGateway(HttpClient httpClient, IOptions<EtsyOptions> options) : IEtsyGateway
{
    private const int PageSize = 100;
    private const int MaxPages = 50;

    public async Task VerifyCredentialsAsync(string shopId, string apiKey, string accessToken, CancellationToken ct)
    {
        using var response = await SendGetAsync(apiKey, accessToken,
            $"shops/{Uri.EscapeDataString(shopId)}/receipts?limit=1&offset=0", ct);
        EnsureSuccess(response.StatusCode);
    }

    public async Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string shopId, string apiKey, string accessToken, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
    {
        var minCreated = windowStart.ToUnixTimeSeconds();
        var maxCreated = windowEnd.ToUnixTimeSeconds();
        var all = new List<SalesLine>();

        for (var page = 0; page < MaxPages; page++)
        {
            var offset = page * PageSize;
            using var response = await SendGetAsync(apiKey, accessToken,
                $"shops/{Uri.EscapeDataString(shopId)}/receipts?min_created={minCreated}&max_created={maxCreated}&limit={PageSize}&offset={offset}", ct);
            EnsureSuccess(response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var (lines, totalCount) = EtsyOrderNormalizer.ParsePage(doc.RootElement, expectedCurrency, all.Count);
            all.AddRange(lines);

            if (offset + PageSize >= totalCount || lines.Count == 0 || all.Count >= 10_000) break;
        }

        var deduped = new Dictionary<(string OrderNumber, int LineNumber), SalesLine>();
        foreach (var line in all)
            deduped[(line.OrderNumber, line.LineNumber)] = line;
        return deduped.Values.OrderBy(x => x.OrderedAt).ThenBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.LineNumber).ToList();
    }

    private async Task<HttpResponseMessage> SendGetAsync(string apiKey, string accessToken, string relativeUrl, CancellationToken ct)
    {
        var baseUri = new Uri(options.Value.BaseUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, relativeUrl));
        request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            return await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            throw new StoreFlowException(502, "etsy_unreachable", "Etsy API sunucusuna ulaşılamadı. Biraz sonra tekrar deneyin.");
        }
    }

    private static void EnsureSuccess(HttpStatusCode status)
    {
        if ((int)status is >= 200 and < 300) return;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new StoreFlowException(400, "etsy_auth_failed", "Etsy API Key, Shop ID veya Access Token doğrulanamadı. transactions_r yetkisini kontrol edin.");
        if (status == HttpStatusCode.TooManyRequests)
            throw new StoreFlowException(429, "etsy_rate_limited", "Etsy API istek sınırına ulaşıldı. Kısa bir süre sonra tekrar deneyin.");
        throw new StoreFlowException(502, "etsy_api_error", $"Etsy API beklenmeyen bir yanıt döndü (HTTP {(int)status}).");
    }
}
