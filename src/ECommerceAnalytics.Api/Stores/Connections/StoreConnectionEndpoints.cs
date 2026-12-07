using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores.Connections;

public static class StoreConnectionEndpoints
{
    private static string Owner(HttpContext c)=>c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private static string Cookie(Guid store,bool secure)=>(secure ? "__Host-" : "")+"Commerce.Shopify."+store.ToString("N");
    public static void MapStoreConnections(this WebApplication app)
    {
        if(!StorePlatform.Enabled(app.Configuration)) return;
        app.MapTrendyolConnections();
        app.MapWooCommerceConnections();
        app.MapIkasConnections();
        app.MapHepsiburadaConnections();
        app.MapEtsyConnections();
        var group=app.MapGroup("/api/stores/{storeId:guid}/connections/shopify").RequireAuthorization().RequireCors("StoreClient").RequireRateLimiting("StoreRead");
        var pilotDomain = app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")
            ? app.Configuration["Shopify:TestPreviewDomain"] : null;
        group.MapGet("/", async (Guid storeId, HttpContext c, StoreConnectionService service, CancellationToken ct) =>
        {
            var state = await service.GetAsync(Owner(c), storeId, ct);
            var available = state.Available && state.Connection is { Status: "connected" } connection
                && connection.ShopDomain == pilotDomain;
            return Results.Ok(state with { TestPreviewAvailable = available });
        });
        if (!string.IsNullOrWhiteSpace(pilotDomain))
        {
            group.MapPost("/test-preview", async (Guid storeId, HttpContext c, StoreService stores, ShopifyTestOrderPreview preview, CancellationToken ct) =>
            {
                var owner = Owner(c);
                var store = await stores.RequireAsync(owner, storeId, ct);
                return Results.Ok(await preview.ReadAsync(owner, store, pilotDomain, ct));
            }).RequireRateLimiting("StoreConnect");
        }
        group.MapPost("/use-settings",async(Guid storeId,HttpContext c,ShopifyConnectionRepository repository,CancellationToken ct)=>
            Results.Ok(await repository.AdoptSettingsAsync(Owner(c),storeId,ct))).RequireRateLimiting("StoreConnect");
        group.MapPost("/prepare", async (Guid storeId, HttpContext c, StoreService stores,
            IShopifyConnectionFlow flow, IShopifyReportPreparation preparation, CancellationToken ct) =>
        {
            await stores.RequireAsync(Owner(c), storeId, ct);
            if (!flow.Available) throw new StoreFlowException(503, "shopify_disabled", "Shopify bağlantısı bu sunucuda henüz açılmadı.");
            var result = await preparation.PrepareAsync(Owner(c), storeId, ct);
            return Results.Accepted($"/api/stores/{storeId}/import-jobs/{result.Job.Id}", result);
        }).RequireRateLimiting("StoreConnect");
        group.MapPut("/live-updates",async(Guid storeId,SetLiveUpdates body,HttpContext c,IShopifyWebhookInbox inbox,CancellationToken ct)=>
            Results.Ok(await inbox.SetAsync(Owner(c),storeId,body.Enabled,ct))).RequireRateLimiting("StoreConnect");
        group.MapPut("/automatic-refresh",async(Guid storeId,SetAutomaticRefresh body,HttpContext c,StoreService stores,IAutomaticRefreshRepository refresh,CancellationToken ct)=>
        {
            await stores.RequireAsync(Owner(c),storeId,ct);
            return Results.Ok(await refresh.SetAsync(Owner(c),storeId,body.Enabled,ct));
        }).RequireRateLimiting("StoreConnect");
        group.MapPost("/orders", async (Guid storeId, HttpContext c, IShopifyConnectionFlow flow,
            ECommerceAnalytics.Application.Stores.Jobs.IImportJobRepository jobs, StoreService stores, CancellationToken ct) =>
        {
            var owner = c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            await stores.RequireAsync(owner, storeId, ct);
            if (!flow.Available) throw new StoreFlowException(503, "shopify_disabled", "Shopify bağlantısı bu sunucuda henüz açılmadı.");
            var job = await jobs.CreateShopifyAsync(owner, storeId, ct);
            return Results.Accepted($"/api/stores/{storeId}/import-jobs/{job.Id}", job);
        }).RequireRateLimiting("StoreConnect");
        group.MapPost("/start",async(Guid storeId,StartShopifyConnection body,HttpContext c,StoreConnectionService service,CancellationToken ct)=>
        {
            var cookie=await c.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if(!cookie.Succeeded || cookie.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)!=Owner(c))
                throw new StoreFlowException(409,"shopify_browser","Shopify bağlantısını web panelinde giriş yaparak başlat.");
            var start=await service.BeginAsync(Owner(c),storeId,body,ct);
            c.Response.Cookies.Append(Cookie(storeId,c.Request.IsHttps),start.BrowserSecret,new CookieOptions
            { HttpOnly=true,Secure=c.Request.IsHttps,SameSite=SameSiteMode.Lax,Path="/",MaxAge=TimeSpan.FromMinutes(10),IsEssential=true });
            return Results.Ok(new { start.AuthorizationUrl });
        }).RequireRateLimiting("StoreConnect");
        group.MapPost("/verify",async(Guid storeId,HttpContext c,StoreConnectionService service,CancellationToken ct)=>Results.Ok(await service.VerifyAsync(Owner(c),storeId,ct))).RequireRateLimiting("StoreConnect");
        group.MapDelete("/",async(Guid storeId,HttpContext c,StoreConnectionService service,CancellationToken ct)=>
        { await service.DisconnectAsync(Owner(c),storeId,ct);return Results.NoContent(); }).RequireRateLimiting("StoreConnect");
        app.MapGet("/api/integrations/shopify/callback",async(HttpContext c,IShopifyConnectionFlow flow,IOptions<AccountMailOptions> mail,CancellationToken ct)=>
        {
            c.Response.Headers.CacheControl="no-store";c.Response.Headers["Referrer-Policy"]="no-referrer";
            c.Response.Headers.XContentTypeOptions="nosniff";c.Response.Headers["Content-Security-Policy"]="default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
            var local=(app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")) && c.Connection.RemoteIpAddress is {} ip && IPAddress.IsLoopback(ip);
            if(!c.Request.IsHttps && !local) return Results.StatusCode(400);
            if(!flow.Available) return Results.NotFound();
            ShopifyAuthorizationContext? context=null;
            var completed=false;
            try
            {
                if(c.Request.QueryString.Value?.Length>8192 || c.Request.Query.Any(x=>x.Value.Count!=1)) throw ShopifySecurity.InvalidCallback();
                var query=c.Request.Query.ToDictionary(x=>x.Key,x=>x.Value.ToString(),StringComparer.Ordinal);
                if(!query.TryGetValue("state",out var state)) throw ShopifySecurity.InvalidCallback();
                context=flow.ReadState(state);
                var secret=c.Request.Cookies[Cookie(context.StoreId,c.Request.IsHttps)] ?? "";
                await flow.CompleteAsync(context,query,secret,ct);
                completed=true;
                return Results.Redirect(new Uri(mail.Value.LinkBaseUrl).GetLeftPart(UriPartial.Authority)+"/#store-connection/"+context.StoreId);
            }
            catch(Exception ex) when(ex is StoreFlowException or ShopifyAccessRejectedException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                var status=ex is StoreFlowException e ? e.Status : 400;
                var message=ex is StoreFlowException s ? s.Message : "Bağlantı tamamlanamadı. Uygulamadan yeniden başlat.";
                var link=HtmlEncoder.Default.Encode(new Uri(mail.Value.LinkBaseUrl).GetLeftPart(UriPartial.Authority));
                return Results.Content("<!doctype html><html lang='tr'><meta name='viewport' content='width=device-width, initial-scale=1'><title>Mağaza bağlantısı</title><h1>Bağlantı tamamlanamadı</h1><p>"+HtmlEncoder.Default.Encode(message)+"</p><a href='"+link+"'>Uygulamaya dön</a></html>","text/html; charset=utf-8",statusCode:status);
            }
            finally
            {
                if(completed && context is not null) c.Response.Cookies.Delete(Cookie(context.StoreId,c.Request.IsHttps),new CookieOptions { HttpOnly=true,Secure=c.Request.IsHttps,SameSite=SameSiteMode.Lax,Path="/" });
            }
        }).RequireRateLimiting("ShopifyCallback");
    }
}

