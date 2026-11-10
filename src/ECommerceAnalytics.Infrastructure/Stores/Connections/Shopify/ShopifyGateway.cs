using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ECommerceAnalytics.Application.Stores;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed record ShopifyTokenGrant(string AccessToken, string RefreshToken, DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt, IReadOnlyList<string> Scopes)
{
    public override string ToString() => nameof(ShopifyTokenGrant);
}
public sealed record ShopifyShop(string Id, string Domain, string Name, string Currency, string TimeZone, IReadOnlyList<string> Scopes);
public sealed class ShopifyAccessRejectedException : Exception;
public interface IShopifyGateway
{
    Task<ShopifyTokenGrant> ExchangeAsync(string shop, string code, CancellationToken ct);
    Task<ShopifyTokenGrant> RefreshAsync(string shop, ShopifyTokenGrant current, CancellationToken ct);
    Task<ShopifyShop> ReadShopAsync(string shop, string accessToken, CancellationToken ct);
}

public sealed partial class ShopifyGateway(HttpClient client, IOptions<ShopifyOptions> options, TimeProvider clock) : IShopifyGateway, IShopifyOrdersGateway
{
    [GeneratedRegex("^gid://shopify/Shop/[1-9][0-9]{0,19}$",RegexOptions.CultureInvariant)]
    private static partial Regex ShopIdPattern();
    private static string[] Scopes(string value)
    {
        if(string.IsNullOrWhiteSpace(value)) throw ShopifySecurity.InvalidResponse();
        var scopes=value.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (scopes.Length is 0 or >100 || scopes.Any(x=>x.Length>80 || x.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_')))
            throw ShopifySecurity.InvalidResponse();
        if (!scopes.Contains("read_orders",StringComparer.Ordinal) && !scopes.Contains("write_orders",StringComparer.Ordinal)) throw ShopifySecurity.Reconnect();
        return scopes;
    }
    public Task<ShopifyTokenGrant> ExchangeAsync(string shop,string code,CancellationToken ct) => TokenAsync(shop,new()
    {
        ["client_id"]=options.Value.ClientId,["client_secret"]=options.Value.ClientSecret,["code"]=code,["expiring"]="1"
    },null,ct);
    public Task<ShopifyTokenGrant> RefreshAsync(string shop,ShopifyTokenGrant current,CancellationToken ct) => TokenAsync(shop,new()
    {
        ["client_id"]=options.Value.ClientId,["client_secret"]=options.Value.ClientSecret,["grant_type"]="refresh_token",["refresh_token"]=current.RefreshToken
    },current,ct);
    private async Task<ShopifyTokenGrant> TokenAsync(string shop,Dictionary<string,string> fields,ShopifyTokenGrant? current,CancellationToken ct)
    {
        var now=clock.GetUtcNow();
        using var request=new HttpRequestMessage(HttpMethod.Post,$"https://{ShopifySecurity.Shop(shop)}/admin/oauth/access_token") { Content=new FormUrlEncodedContent(fields) };
        using var json=await SendAsync(request,ct);
        try
        {
            var root=json.RootElement;
            var access=Secret(root.GetProperty("access_token").GetString());
            var refresh=Secret(root.GetProperty("refresh_token").GetString());
            var expires=Seconds(root.GetProperty("expires_in"));
            var refreshAt=root.TryGetProperty("refresh_token_expires_in",out var refreshSeconds) ? now.AddSeconds(Seconds(refreshSeconds))
                : current?.RefreshExpiresAt ?? throw ShopifySecurity.InvalidResponse();
            if (refreshAt<=now) throw ShopifySecurity.Reconnect();
            var scopes=root.TryGetProperty("scope",out var scope) ? Scopes(scope.GetString()!) : current?.Scopes ?? throw ShopifySecurity.InvalidResponse();
            return new(access,refresh,now.AddSeconds(expires),refreshAt,scopes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        { throw ShopifySecurity.InvalidResponse(); }
    }
    public async Task<ShopifyShop> ReadShopAsync(string shop,string accessToken,CancellationToken ct)
    {
        shop=ShopifySecurity.Shop(shop);
        using var request=new HttpRequestMessage(HttpMethod.Post,$"https://{shop}/admin/api/{ShopifyOptions.ApiVersion}/graphql.json");
        request.Headers.Add("X-Shopify-Access-Token",Secret(accessToken));
        request.Content=JsonContent.Create(new { query="query ConnectionIdentity { shop { id name myshopifyDomain currencyCode ianaTimezone } currentAppInstallation { accessScopes { handle } } }" });
        using var json=await SendAsync(request,ct);
        try
        {
            var root=json.RootElement;
            if (root.TryGetProperty("errors",out var errors) && (errors.ValueKind!=JsonValueKind.Array || errors.GetArrayLength()>0))
            {
                if (errors.ValueKind==JsonValueKind.Array && errors.EnumerateArray().Any(e=>e.TryGetProperty("extensions",out var x) && x.TryGetProperty("code",out var code) && code.GetString()=="THROTTLED"))
                    throw ShopifySecurity.Unavailable();
                if (errors.ValueKind==JsonValueKind.Array && errors.EnumerateArray().Any(e=>e.TryGetProperty("extensions",out var x) && x.TryGetProperty("code",out var code) && code.GetString()=="ACCESS_DENIED")) throw ShopifySecurity.Reconnect();
                throw ShopifySecurity.InvalidResponse();
            }
            var data=root.GetProperty("data"); var s=data.GetProperty("shop");
            var id=s.GetProperty("id").GetString()!;
            var domain=ShopifySecurity.Shop(s.GetProperty("myshopifyDomain").GetString());
            if (domain!=shop || !ShopIdPattern().IsMatch(id)) throw ShopifySecurity.InvalidResponse();
            var name=Text(s.GetProperty("name"),200);var currency=Text(s.GetProperty("currencyCode"),3);var zone=Text(s.GetProperty("ianaTimezone"),100);
            if (currency.Length!=3 || currency.Any(c=>!char.IsAsciiLetterUpper(c))) throw ShopifySecurity.InvalidResponse();
            var scopes=Scopes(string.Join(',',data.GetProperty("currentAppInstallation").GetProperty("accessScopes").EnumerateArray().Select(x=>x.GetProperty("handle").GetString())));
            return new(id,domain,name,currency,zone,scopes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or NullReferenceException)
        { throw ShopifySecurity.InvalidResponse(); }
    }
    private static string Text(JsonElement element,int max)
    {
        var value=element.GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length>max || value.Any(char.IsControl)) throw ShopifySecurity.InvalidResponse();
        return value;
    }
    private static string Secret(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length>4096 || value.Any(char.IsControl)) throw ShopifySecurity.InvalidResponse();
        return value;
    }
    private static int Seconds(JsonElement element)
    {
        if (!element.TryGetInt32(out var seconds) || seconds is <=0 or >31_536_000) throw ShopifySecurity.InvalidResponse();
        return seconds;
    }
    private async Task<JsonDocument> SendAsync(HttpRequestMessage request,CancellationToken ct,int limit=65_536,int depth=16, bool orderQuery=false)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(10));
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized) throw new ShopifyAccessRejectedException();
            if (response.StatusCode is HttpStatusCode.TooManyRequests || (int)response.StatusCode>=500) throw ShopifySecurity.Unavailable();
            if ((int)response.StatusCode is >=300 and <400) throw ShopifySecurity.InvalidResponse();
            if (response.StatusCode == HttpStatusCode.Forbidden && orderQuery) throw OrderAccessDenied();
            if (response.StatusCode==HttpStatusCode.Forbidden && request.RequestUri!.AbsolutePath.EndsWith("/graphql.json",StringComparison.Ordinal)) throw new ShopifyAccessRejectedException();
            if (response.Content.Headers.ContentLength>limit) throw ShopifySecurity.InvalidResponse();
            await using var stream=await response.Content.ReadAsStreamAsync(deadline.Token);
            using var memory=new MemoryStream();var buffer=new byte[8192];int count;
            while ((count=await stream.ReadAsync(buffer,deadline.Token))>0)
            { if (memory.Length+count>limit) throw ShopifySecurity.InvalidResponse();memory.Write(buffer,0,count); }
            var json=JsonDocument.Parse(memory.ToArray(),new JsonDocumentOptions { MaxDepth=depth });
            if (!response.IsSuccessStatusCode)
            {
                using(json)
                {
                    if (response.StatusCode==HttpStatusCode.BadRequest && request.RequestUri!.AbsolutePath=="/admin/oauth/access_token"
                        && json.RootElement.ValueKind==JsonValueKind.Object && json.RootElement.TryGetProperty("error",out var error)
                        && error.ValueKind==JsonValueKind.String && error.GetString() is "invalid_grant" or "invalid_token" or "invalid_refresh_token") throw new ShopifyAccessRejectedException();
                    throw ShopifySecurity.InvalidResponse();
                }
            }
            return json;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw ShopifySecurity.Unavailable(); }
        catch (HttpRequestException) { throw ShopifySecurity.Unavailable(); }
        catch (JsonException) { throw ShopifySecurity.InvalidResponse(); }
    }
}
