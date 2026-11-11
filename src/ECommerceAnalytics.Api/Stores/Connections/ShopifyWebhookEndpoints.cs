using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores.Connections;

public static partial class ShopifyWebhookEndpoints
{
    private static readonly Counter<long> Receipts=new Meter("Commerce.ShopifyWebhooks").CreateCounter<long>("shopify_webhook_receipt");
    public static void MapShopifyWebhooks(this WebApplication app)
    {
        if(!StorePlatform.Enabled(app.Configuration)) return;
        app.MapPost("/api/integrations/shopify/webhooks",async(HttpContext c,IShopifyWebhookInbox inbox,IOptions<ShopifyOptions> options,ILoggerFactory logs,CancellationToken ct)=>
        {
            c.Response.Headers.CacheControl="no-store";c.Response.Headers.XContentTypeOptions="nosniff";
            if(!options.Value.Enabled || !options.Value.WebhooksEnabled) return Results.NotFound();
            var local=(app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")) && c.Connection.RemoteIpAddress is {} ip && IPAddress.IsLoopback(ip);
            if(!c.Request.IsHttps && !local) return Results.StatusCode(400);
            if(!MediaTypeHeaderValue.TryParse(c.Request.ContentType,out var content) || !string.Equals(content.MediaType,"application/json",StringComparison.OrdinalIgnoreCase) || c.Request.Headers.ContentEncoding.Count>0) return Results.StatusCode(415);
            if(c.Request.ContentLength>ShopifyWebhookSecurity.MaxBytes) return Results.StatusCode(413);
            var limit=c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if(limit is {IsReadOnly:false}) limit.MaxRequestBodySize=ShopifyWebhookSecurity.MaxBytes;
            string Header(string name)=>c.Request.Headers.TryGetValue(name,out var value) && value.Count==1 ? value.ToString() : "";
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                using var body=new MemoryStream();var buffer=new byte[16_384];int size;
                while((size=await c.Request.Body.ReadAsync(buffer,deadline.Token))>0)
                {
                    if(body.Length+size>ShopifyWebhookSecurity.MaxBytes) return Results.StatusCode(413);
                    await body.WriteAsync(buffer.AsMemory(0,size),deadline.Token);
                }
                var bytes=body.ToArray();
                if(!ShopifyWebhookSecurity.ValidSignature(bytes,Header("X-Shopify-Hmac-Sha256"),options.Value.ClientSecret))
                { Receipts.Add(1,new KeyValuePair<string,object?>("outcome","invalid_signature"));return Results.StatusCode(401); }
                var notice=ShopifyWebhookSecurity.Parse(bytes,Header("X-Shopify-Shop-Domain"),Header("X-Shopify-Topic"),Header("X-Shopify-Webhook-Id"));
                if(notice is null) return Results.StatusCode(400);
                var result=await inbox.ReceiveAsync(notice,deadline.Token);
                Receipts.Add(1,new KeyValuePair<string,object?>("outcome",result.ToString().ToLowerInvariant()));
                // Shopify'a yalnızca kalıcı kayıt tamamlandıktan sonra başarı dönülür.
                // Tanınmayan veya izni kapalı mağazalar için aynı yanıt kullanılır.
                return Results.Ok();
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
            catch(BadHttpRequestException ex) when(ex.StatusCode==413) { return Results.StatusCode(413); }
            catch(Exception)
            {
                logs.CreateLogger("ShopifyWebhook").LogWarning("Shopify bildirimi kalıcı olarak alınamadı; sağlayıcı yeniden deneyebilir.");
                c.Response.Headers.RetryAfter="60";return Results.StatusCode(503);
            }
        }).RequireRateLimiting("ShopifyWebhook");
    }
}
