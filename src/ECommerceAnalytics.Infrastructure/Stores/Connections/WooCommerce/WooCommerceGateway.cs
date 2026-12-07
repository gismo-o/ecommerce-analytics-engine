using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.WooCommerce;

public interface IWooCommerceGateway
{
    Task VerifyCredentialsAsync(Uri storeOrigin, string consumerKey, string consumerSecret, CancellationToken ct);
    Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(Uri storeOrigin, string consumerKey, string consumerSecret, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct);
}

public sealed class WooCommerceGateway(HttpClient httpClient) : IWooCommerceGateway
{
    private const int PageSize = 100;
    private const int MaxPages = 50;

    public static Uri ValidateStoreUrl(string raw)
    {
        var trimmed = (raw ?? "").Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal) && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new StoreFlowException(400, "invalid_woocommerce_url", "WooCommerce mağaza adresi HTTPS olmalıdır (ör. https://magazam.com).");
        if (!trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            trimmed = "https://" + trimmed.TrimStart('/');

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" ||
            uri.UserInfo.Length > 0 ||
            uri.Query.Length > 0 ||
            uri.Fragment.Length > 0 ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !uri.Host.Contains('.') ||
            uri.IsLoopback ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(uri.Host, out _))
        {
            throw new StoreFlowException(400, "invalid_woocommerce_url", "Geçerli bir herkese açık HTTPS WooCommerce mağaza adresi girin (ör. magazam.com).");
        }

        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
    }

    public async Task VerifyCredentialsAsync(Uri storeOrigin, string consumerKey, string consumerSecret, CancellationToken ct)
    {
        using var response = await SendGetAsync(storeOrigin, consumerKey, consumerSecret, "wp-json/wc/v3/orders?per_page=1&page=1", ct);
        EnsureSuccess(response.StatusCode);
    }

    public async Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(Uri storeOrigin, string consumerKey, string consumerSecret, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
    {
        var after = Uri.EscapeDataString(windowStart.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss"));
        var before = Uri.EscapeDataString(windowEnd.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss"));
        var all = new List<SalesLine>();

        for (var page = 1; page <= MaxPages; page++)
        {
            using var response = await SendGetAsync(storeOrigin, consumerKey, consumerSecret,
                $"wp-json/wc/v3/orders?after={after}&before={before}&per_page={PageSize}&page={page}&orderby=date&order=desc", ct);
            EnsureSuccess(response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var pageLines = WooCommerceOrderNormalizer.ParsePage(doc.RootElement, expectedCurrency, all.Count);
            all.AddRange(pageLines);

            var totalPages = response.Headers.TryGetValues("X-WP-TotalPages", out var vals) && int.TryParse(vals.FirstOrDefault(), out var tp) ? tp : 1;
            if (page >= totalPages || all.Count >= 10_000 || doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                break;
        }

        var deduped = new Dictionary<(string OrderNumber, int LineNumber), SalesLine>();
        foreach (var line in all)
            deduped[(line.OrderNumber, line.LineNumber)] = line;
        return deduped.Values.OrderBy(x => x.OrderedAt).ThenBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.LineNumber).ToList();
    }

    private async Task<HttpResponseMessage> SendGetAsync(Uri storeOrigin, string consumerKey, string consumerSecret, string relativeUrl, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(storeOrigin, relativeUrl));
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{consumerKey}:{consumerSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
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
            throw new StoreFlowException(502, "woocommerce_unreachable", "WooCommerce mağazasına ulaşılamadı. Adresi ve REST API ayarlarını kontrol edin.");
        }
    }

    private static void EnsureSuccess(HttpStatusCode status)
    {
        if ((int)status is >= 200 and < 300) return;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new StoreFlowException(400, "woocommerce_auth_failed", "WooCommerce Consumer Key veya Consumer Secret doğrulanamadı. Okuma yetkisini kontrol edin.");
        if (status == HttpStatusCode.NotFound)
            throw new StoreFlowException(400, "woocommerce_api_not_found", "WooCommerce REST API (/wp-json/wc/v3) bulunamadı. Kalıcı bağlantıları (Permalinks) kontrol edin.");
        throw new StoreFlowException(502, "woocommerce_api_error", $"WooCommerce API beklenmeyen bir yanıt döndü (HTTP {(int)status}).");
    }
}
