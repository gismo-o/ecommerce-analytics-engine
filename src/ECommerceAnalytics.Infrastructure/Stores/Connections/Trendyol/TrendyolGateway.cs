using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;

public interface ITrendyolGateway
{
    Task VerifyCredentialsAsync(string sellerId, string apiKey, string apiSecret, CancellationToken ct);
    Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string sellerId, string apiKey, string apiSecret, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct);
}

public sealed class TrendyolGateway(HttpClient httpClient, IOptions<TrendyolOptions> options) : ITrendyolGateway
{
    private const int PageSize = 200;
    private const int MaxPages = 50;

    public async Task VerifyCredentialsAsync(string sellerId, string apiKey, string apiSecret, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var start = now.AddDays(-7).ToUnixTimeMilliseconds();
        var end = now.ToUnixTimeMilliseconds();
        using var response = await SendGetAsync(sellerId, apiKey, apiSecret,
            $"integration/order/sellers/{Uri.EscapeDataString(sellerId)}/orders?startDate={start}&endDate={end}&page=0&size=1", ct);
        EnsureSuccess(response.StatusCode);
    }

    public async Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string sellerId, string apiKey, string apiSecret, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
    {
        var startMs = windowStart.ToUnixTimeMilliseconds();
        var endMs = windowEnd.ToUnixTimeMilliseconds();
        var all = new List<SalesLine>();

        for (var page = 0; page < MaxPages; page++)
        {
            using var response = await SendGetAsync(sellerId, apiKey, apiSecret,
                $"integration/order/sellers/{Uri.EscapeDataString(sellerId)}/orders?startDate={startMs}&endDate={endMs}&page={page}&size={PageSize}&orderByField=PackageLastModifiedDate&orderByDirection=DESC", ct);
            EnsureSuccess(response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var (lines, totalPages) = TrendyolOrderNormalizer.ParsePage(doc.RootElement, all.Count);
            all.AddRange(lines);

            if (page + 1 >= totalPages || all.Count >= 10_000) break;
        }

        // Aynı sipariş numarası + satır numarası tekrarını tekilleştir.
        var deduped = new Dictionary<(string OrderNumber, int LineNumber), SalesLine>();
        foreach (var line in all)
            deduped[(line.OrderNumber, line.LineNumber)] = line;
        return deduped.Values.OrderBy(x => x.OrderedAt).ThenBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.LineNumber).ToList();
    }

    private async Task<HttpResponseMessage> SendGetAsync(string sellerId, string apiKey, string apiSecret, string relativeUrl, CancellationToken ct)
    {
        var baseUri = new Uri(options.Value.BaseUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, relativeUrl));
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{apiKey}:{apiSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        request.Headers.TryAddWithoutValidation("User-Agent", $"{sellerId} - SelfIntegration");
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
            throw new StoreFlowException(502, "trendyol_unreachable", "Trendyol API sunucusuna ulaşılamadı. Biraz sonra tekrar deneyin.");
        }
    }

    private static void EnsureSuccess(HttpStatusCode status)
    {
        if ((int)status is >= 200 and < 300) return;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new StoreFlowException(400, "trendyol_auth_failed", "Trendyol Satıcı ID, API Key veya API Secret doğrulanamadı. Satıcı panelinden bilgilerinizi kontrol edin.");
        if (status == HttpStatusCode.TooManyRequests)
            throw new StoreFlowException(429, "trendyol_rate_limited", "Trendyol API istek sınırına ulaşıldı. Kısa bir süre sonra tekrar deneyin.");
        throw new StoreFlowException(502, "trendyol_api_error", $"Trendyol API beklenmeyen bir yanıt döndü (HTTP {(int)status}).");
    }
}
