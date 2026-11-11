using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public static class ShopifyWebhookSecurity
{
    public const int MaxBytes = 1024 * 1024;
    public static bool ValidSignature(ReadOnlySpan<byte> body, string? signature, string secret)
    {
        if(signature is not { Length: 44 } || secret.Length<32) return false;
        Span<byte> received=stackalloc byte[32];
        if(!Convert.TryFromBase64String(signature,received,out var written) || written!=32) return false;
        var expected=HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),body);
        return CryptographicOperations.FixedTimeEquals(received,expected);
    }
    public static ShopifyWebhookNotice? Parse(ReadOnlyMemory<byte> body, string domain, string topic, string delivery)
    {
        if(body.Length is 0 or > MaxBytes || !Guid.TryParseExact(delivery,"D",out var id) || id==Guid.Empty ||
            topic is not ("orders/create" or "orders/updated" or "orders/paid" or "orders/cancelled" or "refunds/create")) return null;
        try
        {
            if(ShopifySecurity.Shop(domain)!=domain) return null;
            using var json=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=32});
            var root=json.RootElement;
            if(root.ValueKind!=JsonValueKind.Object) return null;
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var field in root.EnumerateObject()) if(!names.Add(field.Name)) return null;
            if(!root.TryGetProperty("id",out var resource) || !resource.TryGetUInt64(out var resourceId) || resourceId==0) return null;
            if(topic=="refunds/create" && (!root.TryGetProperty("order_id",out var order) || !order.TryGetUInt64(out var orderId) || orderId==0)) return null;
            // Başlıklar imza kapsamında değildir. Yalnızca yeniden doğrulama sinyali taşırlar;
            // gelen tutar, müşteri veya kaynak kimliği hiçbir satış kaydına uygulanmaz.
            var digest=Convert.ToHexString(SHA256.HashData(body.Span));
            var fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(domain+"\n"+topic+"\n"+digest)));
            return new(domain,topic,id,fingerprint);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or Application.Stores.StoreFlowException) { return null; }
    }
}
