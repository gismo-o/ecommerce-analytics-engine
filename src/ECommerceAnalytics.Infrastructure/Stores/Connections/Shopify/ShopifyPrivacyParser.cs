using System.Globalization;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public static class ShopifyPrivacyParser
{
    public static ShopifyPrivacyNotice? Parse(ReadOnlyMemory<byte> body,string action,string domain,string topic,string delivery)
    {
        if(body.Length is 0 or > ShopifyWebhookSecurity.MaxBytes || !Guid.TryParseExact(delivery,"D",out var deliveryId) || deliveryId==Guid.Empty) return null;
        var expected=action switch { "customers-data-request"=>"customers/data_request","customers-redact"=>"customers/redact","shop-redact"=>"shop/redact","app-uninstalled"=>"app/uninstalled",_=>null };
        if(expected is null || topic!=expected) return null;
        try
        {
            using var json=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=32});var root=json.RootElement;
            if(root.ValueKind!=JsonValueKind.Object) return null;
            var names=root.EnumerateObject().Select(p=>p.Name).ToArray();
            if(names.Distinct(StringComparer.Ordinal).Count()!=names.Length) return null;
            string Id(JsonElement value)=>value.TryGetUInt64(out var id) && id>0 ? id.ToString(CultureInfo.InvariantCulture) : throw new FormatException();
            string shop;string signedDomain;
            if(action=="app-uninstalled")
            {
                if(root.TryGetProperty("shop_id",out _)) return null;
                shop=Id(root.GetProperty("id"));signedDomain=root.GetProperty("myshopify_domain").GetString()!;
            }
            else
            {
                var allowed=action switch {
                    "customers-data-request"=>new[]{"shop_id","shop_domain","customer","orders_requested","data_request"},
                    "customers-redact"=>new[]{"shop_id","shop_domain","customer","orders_to_redact"},
                    _=>new[]{"shop_id","shop_domain"} };
                if(names.Any(n=>!allowed.Contains(n,StringComparer.Ordinal))) return null;
                shop=Id(root.GetProperty("shop_id"));signedDomain=root.GetProperty("shop_domain").GetString()!;
            }
            if(ShopifySecurity.Shop(signedDomain)!=signedDomain || domain!=signedDomain) return null;
            string? customer=null;string? request=null;string[] orders=[];
            if(action is "customers-data-request" or "customers-redact")
            {
                var subject=root.GetProperty("customer");
                if(subject.ValueKind!=JsonValueKind.Object) return null;
                if(subject.TryGetProperty("id",out var customerId) && customerId.ValueKind!=JsonValueKind.Null) customer=Id(customerId);
                var list=root.GetProperty(action=="customers-redact" ? "orders_to_redact" : "orders_requested");
                if(list.ValueKind!=JsonValueKind.Array || list.GetArrayLength()>10000) return null;
                orders=list.EnumerateArray().Select(Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                if(action=="customers-data-request") request=Id(root.GetProperty("data_request").GetProperty("id"));
            }
            var kind=action switch {"customers-data-request"=>"data_request","customers-redact"=>"customer_redact","shop-redact"=>"shop_redact",_=>"uninstalled"};
            return new(kind,deliveryId,new("gid://shopify/Shop/"+shop,signedDomain,customer,orders,request));
        }
        catch(Exception ex) when(ex is JsonException or FormatException or InvalidOperationException or KeyNotFoundException or Application.Stores.StoreFlowException or ArgumentNullException) { return null; }
    }
}
