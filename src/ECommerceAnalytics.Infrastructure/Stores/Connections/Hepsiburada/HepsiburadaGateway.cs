using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Hepsiburada;

public interface IHepsiburadaGateway
{
    Task VerifyCredentialsAsync(string merchantId, string serviceKey, string userAgent, CancellationToken ct);
    Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string merchantId, string serviceKey, string userAgent, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct);
}

public sealed class HepsiburadaGateway(HttpClient httpClient, IOptions<HepsiburadaOptions> options) : IHepsiburadaGateway
{
    private const int PageSize = 100;
    private const int MaxPages = 50;

    public async Task VerifyCredentialsAsync(string merchantId, string serviceKey, string userAgent, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var begin = Uri.EscapeDataString(now.AddDays(-7).ToString("yyyy-MM-dd HH:mm"));
        var end = Uri.EscapeDataString(now.ToString("yyyy-MM-dd HH:mm"));
        using var response = await SendGetAsync(merchantId, serviceKey, userAgent,
            $"orders/merchantid/{Uri.EscapeDataString(merchantId)}?begindate={begin}&enddate={end}&offset=0&limit=1", ct);
        EnsureSuccess(response.StatusCode);
    }

    public async Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string merchantId, string serviceKey, string userAgent, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
    {
        var begin = Uri.EscapeDataString(windowStart.UtcDateTime.ToString("yyyy-MM-dd HH:mm"));
        var end = Uri.EscapeDataString(windowEnd.UtcDateTime.ToString("yyyy-MM-dd HH:mm"));
        var all = new List<SalesLine>();

        for (var page = 0; page < MaxPages; page++)
        {
            var offset = page * PageSize;
            using var response = await SendGetAsync(merchantId, serviceKey, userAgent,
                $"orders/merchantid/{Uri.EscapeDataString(merchantId)}?begindate={begin}&enddate={end}&offset={offset}&limit={PageSize}", ct);
            EnsureSuccess(response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var (lines, totalCount) = HepsiburadaOrderNormalizer.ParsePage(doc.RootElement, all.Count);
            all.AddRange(lines);

            if (offset + PageSize >= totalCount || lines.Count == 0 || all.Count >= 10_000) break;
        }

        var deduped = new Dictionary<(string OrderNumber, int LineNumber), SalesLine>();
        foreach (var line in all)
            deduped[(line.OrderNumber, line.LineNumber)] = line;
        return deduped.Values.OrderBy(x => x.OrderedAt).ThenBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.LineNumber).ToList();
    }

    private async Task<HttpResponseMessage> SendGetAsync(string merchantId, string serviceKey, string userAgent, string relativeUrl, CancellationToken ct)
    {
        var baseUri = new Uri(options.Value.BaseUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, relativeUrl));
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{merchantId}:{serviceKey}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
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
            throw new StoreFlowException(502, "hepsiburada_unreachable", "Hepsiburada API sunucusuna ulaşılamadı. Biraz sonra tekrar deneyin.");
        }
    }

    private static void EnsureSuccess(HttpStatusCode status)
    {
        if ((int)status is >= 200 and < 300) return;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new StoreFlowException(400, "hepsiburada_auth_failed", "Hepsiburada Merchant ID, Servis Anahtarı veya User-Agent doğrulanamadı.");
        if (status == HttpStatusCode.TooManyRequests)
            throw new StoreFlowException(429, "hepsiburada_rate_limited", "Hepsiburada API istek sınırına ulaşıldı. Kısa bir süre sonra tekrar deneyin.");
        throw new StoreFlowException(502, "hepsiburada_api_error", $"Hepsiburada API beklenmeyen yanıt döndü (HTTP {(int)status}).");
    }
}
