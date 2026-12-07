using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ECommerceAnalytics.Application.Stores;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Ikas;

public interface IIkasGateway
{
    Task VerifyCredentialsAsync(string storeName, string clientId, string clientSecret, CancellationToken ct);
    Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string storeName, string clientId, string clientSecret, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct);
}

public sealed class IkasGateway(HttpClient httpClient, IOptions<IkasOptions> options) : IIkasGateway
{
    private const int PageSize = 100;
    private const int MaxPages = 50;

    private const string ListOrdersQuery = """
        query($page: Int!, $limit: Int!, $gte: Timestamp!, $lte: Timestamp!) {
          listOrder(pagination: { page: $page, limit: $limit }, orderedAt: { gte: $gte, lte: $lte }) {
            hasNext
            data {
              id
              orderNumber
              orderedAt
              status
              currencyCode
              customer { id }
              orderLineItems {
                id
                quantity
                price
                discountPrice
                status
                variant { sku name }
              }
            }
          }
        }
        """;

    public static string NormalizeStoreName(string raw)
    {
        var s = (raw ?? "").Trim().ToLowerInvariant();
        if (s.StartsWith("https://", StringComparison.Ordinal)) s = s["https://".Length..];
        if (s.StartsWith("http://", StringComparison.Ordinal)) s = s["http://".Length..];
        var slash = s.IndexOf('/');
        if (slash >= 0) s = s[..slash];
        if (s.EndsWith(".myikas.com", StringComparison.Ordinal)) s = s[..^".myikas.com".Length];
        if (!Regex.IsMatch(s, "^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]$"))
            throw new StoreFlowException(400, "invalid_ikas_store", "Geçerli bir ikas mağaza adı girin (ör. magazam veya magazam.myikas.com).");
        return s;
    }

    public async Task VerifyCredentialsAsync(string storeName, string clientId, string clientSecret, CancellationToken ct)
    {
        _ = await AcquireAccessTokenAsync(storeName, clientId, clientSecret, ct);
    }

    public async Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string storeName, string clientId, string clientSecret, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
    {
        var token = await AcquireAccessTokenAsync(storeName, clientId, clientSecret, ct);
        var gte = windowStart.ToUnixTimeMilliseconds();
        var lte = windowEnd.ToUnixTimeMilliseconds();
        var all = new List<SalesLine>();

        for (var page = 1; page <= MaxPages; page++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, options.Value.GraphQlUrl);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = JsonContent.Create(new
            {
                query = ListOrdersQuery,
                variables = new { page, limit = PageSize, gte, lte }
            });

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));

            HttpResponseMessage response;
            try { response = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { throw new StoreFlowException(502, "ikas_unreachable", "ikas API sunucusuna ulaşılamadı. Biraz sonra tekrar deneyin."); }

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    throw new StoreFlowException(400, "ikas_auth_failed", "ikas erişim yetkisi doğrulanamadı. Client ID ve Client Secret bilgilerinizi kontrol edin.");
                if (!response.IsSuccessStatusCode)
                    throw new StoreFlowException(502, "ikas_api_error", $"ikas API beklenmeyen bir yanıt döndü (HTTP {(int)response.StatusCode}).");

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var (lines, hasNext) = IkasOrderNormalizer.ParsePage(doc.RootElement, expectedCurrency, all.Count);
                all.AddRange(lines);
                if (!hasNext || all.Count >= 10_000) break;
            }
        }

        var deduped = new Dictionary<(string OrderNumber, int LineNumber), SalesLine>();
        foreach (var line in all)
            deduped[(line.OrderNumber, line.LineNumber)] = line;
        return deduped.Values.OrderBy(x => x.OrderedAt).ThenBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.LineNumber).ToList();
    }

    private async Task<string> AcquireAccessTokenAsync(string storeName, string clientId, string clientSecret, CancellationToken ct)
    {
        var tokenUrl = $"https://{storeName}.myikas.com/api/admin/oauth/token";
        using var req = new HttpRequestMessage(HttpMethod.Post, tokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret
            })
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));

        HttpResponseMessage response;
        try { response = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { throw new StoreFlowException(502, "ikas_unreachable", "ikas mağaza sunucusuna ulaşılamadı. Mağaza adını kontrol edin."); }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new StoreFlowException(400, "ikas_auth_failed", "ikas Client ID veya Client Secret doğrulanamadı.");
            if (!response.IsSuccessStatusCode)
                throw new StoreFlowException(502, "ikas_api_error", $"ikas kimlik sunucusu beklenmeyen yanıt döndü (HTTP {(int)response.StatusCode}).");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("access_token", out var tokenProp) || string.IsNullOrWhiteSpace(tokenProp.GetString()))
                throw new StoreFlowException(502, "ikas_invalid_token", "ikas erişim anahtarı alınamadı.");
            return tokenProp.GetString()!;
        }
    }
}
