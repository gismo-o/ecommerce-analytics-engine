using System.Security.Cryptography;
using System.Text;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyPrivacyRules(IOptions<ShopifyOptions> options)
{
    private static CommandDefinition Cmd(string sql,object args,NpgsqlTransaction tx,CancellationToken ct)=>new(sql,args,tx,cancellationToken:ct);
    public string Tag(string kind,string shop,string value="")
    {
        if(!ShopifyOptions.ValidPrivacyKey(options.Value.PrivacyHashKey)) throw new StoreFlowException(503,"privacy_key","Gizlilik koruma ayarı doğrulanamadı. Aktarım durduruldu.");
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.PrivacyHashKey),Encoding.UTF8.GetBytes("Commerce.Privacy.v1\0"+kind+"\0"+shop+"\0"+value)));
    }
    public async Task EnsureKeyAsync(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {
        _=Tag("key","");
        var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(options.Value.PrivacyHashKey)));
        await c.ExecuteAsync(Cmd("INSERT INTO operations.shopify_privacy_key(id,key_digest) VALUES(1,@digest) ON CONFLICT(id) DO NOTHING",new{digest},tx,ct));
        var known=await c.ExecuteScalarAsync<string>(Cmd("SELECT key_digest FROM operations.shopify_privacy_key WHERE id=1",new{},tx,ct));
        if(known is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(digest),Encoding.ASCII.GetBytes(known)))
            throw new StoreFlowException(503,"privacy_key","Gizlilik koruma anahtarı değişmiş. Silinen verilerin geri gelmemesi için aktarım durduruldu.");
    }
    public async Task<IReadOnlyList<SalesLine>> FilterAsync(NpgsqlConnection c,NpgsqlTransaction tx,ShopifyImportBinding binding,IReadOnlyList<SalesLine> lines,CancellationToken ct)
    {
        if(!await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_erasure_guards)",new{},tx,ct))) return lines;
        await EnsureKeyAsync(c,tx,ct);var shop=Tag("shop",binding.RemoteShopId);
        var guards=(await c.QueryAsync<(string Kind,string Tag)>(Cmd("SELECT kind,resource_tag AS Tag FROM operations.shopify_erasure_guards WHERE shop_tag=@shop",new{shop},tx,ct))).ToArray();
        var blocked=guards.ToHashSet();
        if(blocked.Contains(("installation",Tag("installation",binding.RemoteShopId,binding.AuthorizationId.ToString("N")))))
            throw new StoreFlowException(409,"privacy_changed","Bu Shopify bağlantısının verileri silindi. Mağazanı yeniden bağla.");
        var removed=lines.GroupBy(l=>l.OrderNumber).Where(g=>blocked.Contains(("order",Tag("order",binding.RemoteShopId,g.Key))) || g.Any(l=>l.CustomerCode is not null && blocked.Contains(("customer",Tag("customer",binding.RemoteShopId,l.CustomerCode)))))
            .Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        return removed.Count==0 ? lines : lines.Where(l=>!removed.Contains(l.OrderNumber)).ToArray();
    }
    public async Task AddGuardsAsync(NpgsqlConnection c,NpgsqlTransaction tx,ShopifyPrivacySelector selector,Guid? authorization,bool wholeShop,CancellationToken ct)
    {
        await EnsureKeyAsync(c,tx,ct);var shop=Tag("shop",selector.ShopId);
        var entries=new List<(string Kind,string Tag)>();
        if(wholeShop && authorization is {} epoch) entries.Add(("installation",Tag("installation",selector.ShopId,epoch.ToString("N"))));
        if(!wholeShop)
        {
            if(selector.CustomerId is {} customer) entries.Add(("customer",Tag("customer",selector.ShopId,"gid://shopify/Customer/"+customer)));
            entries.AddRange(selector.Orders.Select(id=>("order",Tag("order",selector.ShopId,"gid://shopify/Order/"+id))));
        }
        var ordered=entries.Distinct().OrderBy(e=>e.Kind,StringComparer.Ordinal).ThenBy(e=>e.Tag,StringComparer.Ordinal).ToArray();
        await c.ExecuteAsync(Cmd("INSERT INTO operations.shopify_erasure_guards(shop_tag,kind,resource_tag) SELECT @shop,kind,tag FROM unnest(@kinds::text[],@tags::text[]) AS entry(kind,tag) ON CONFLICT DO NOTHING",new{shop,kinds=ordered.Select(e=>e.Kind).ToArray(),tags=ordered.Select(e=>e.Tag).ToArray()},tx,ct));
    }
}
