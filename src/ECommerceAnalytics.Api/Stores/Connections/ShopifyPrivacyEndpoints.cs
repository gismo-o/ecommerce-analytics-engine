using System.Security.Claims;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Accounts;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.AspNetCore.Identity;

namespace ECommerceAnalytics.Api.Stores.Connections;

public static class ShopifyPrivacyEndpoints
{
    private sealed class ExportResult(IResult result) : IResult
    {
        private static readonly SemaphoreSlim Slots=new(2,2);
        public async Task ExecuteAsync(HttpContext context)
        {
            if(!await Slots.WaitAsync(0,context.RequestAborted))
            { context.Response.Headers.Remove("Content-Disposition");context.Response.Headers.RetryAfter="60";context.Response.StatusCode=429;return; }
            try { await result.ExecuteAsync(context); }
            finally { Slots.Release(); }
        }
    }
    private static string Owner(HttpContext c)=>c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private static async Task AuthenticateAsync(HttpContext c,StoreService stores,Guid id,string password,SignInManager<StoreUser> signIn,CancellationToken ct)
    {
        await stores.RequireAsync(Owner(c),id,ct);
        var user=await signIn.UserManager.GetUserAsync(c.User);
        if(user is null || password is null || password.Length is <12 or >128 || !(await signIn.CheckPasswordSignInAsync(user,password,true)).Succeeded)
            throw new StoreFlowException(403,"privacy_password","İşlemi tamamlamak için güncel hesap parolanı doğrula.");
    }
    public static void MapPrivateShopifyPrivacy(this WebApplication app)
    {
        if(!StorePlatform.Enabled(app.Configuration)) return;
        var group=app.MapGroup("/api/stores/{id:guid}/privacy").RequireAuthorization().RequireCors("StoreClient");
        group.MapGet("/",async(Guid id,HttpContext c,ShopifyPrivacyService privacy,CancellationToken ct)=>Results.Ok(await privacy.ListAsync(Owner(c),id,ct))).RequireRateLimiting("StoreRead");
        group.MapPost("/{requestId:guid}/export",async(Guid id,Guid requestId,PrivacyAction body,HttpContext c,StoreService stores,ShopifyPrivacyService privacy,SignInManager<StoreUser> signIn,CancellationToken ct)=>
        {
            await AuthenticateAsync(c,stores,id,body.Password,signIn,ct);
            await privacy.PrepareExportAsync(Owner(c),id,requestId,ct);
            c.Response.Headers.ContentDisposition="attachment; filename=customer-data.json";
            return (IResult)new ExportResult(Results.Json(new{requestId,records=privacy.ExportAsync(Owner(c),id,requestId,ct)}));
        }).RequireRateLimiting("PrivacyWrite");
        group.MapPost("/{requestId:guid}/complete",async(Guid id,Guid requestId,PrivacyAction body,HttpContext c,StoreService stores,ShopifyPrivacyService privacy,SignInManager<StoreUser> signIn,CancellationToken ct)=>
        {
            await AuthenticateAsync(c,stores,id,body.Password,signIn,ct);
            await privacy.ActAsync(Owner(c),id,requestId,body.Action,ct);return Results.NoContent();
        }).RequireRateLimiting("PrivacyWrite");
    }
}
