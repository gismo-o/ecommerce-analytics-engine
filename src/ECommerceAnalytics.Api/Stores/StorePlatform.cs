using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.HttpOverrides;
using System.Threading.RateLimiting;
using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Accounts;
using ECommerceAnalytics.Infrastructure.Billing;
using ECommerceAnalytics.Infrastructure.Observability;
using ECommerceAnalytics.Infrastructure.Stores;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Infrastructure.Stores.Importing;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using ECommerceAnalytics.Api.Stores.Jobs;
using ECommerceAnalytics.Api.Stores.Connections;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Etsy;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Hepsiburada;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Ikas;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;
using ECommerceAnalytics.Infrastructure.Stores.Connections.WooCommerce;

namespace ECommerceAnalytics.Api.Stores;

public static class StorePlatform
{
    public static bool Enabled(IConfiguration configuration) => configuration.GetValue<bool>("StoreAccounts:Enabled");
    public static void AddStorePlatform(this WebApplicationBuilder builder, string connectionString)
    {
        if (!Enabled(builder.Configuration)) return;
        var services = builder.Services;
        var local = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");
        var keys = services.AddDataProtection().SetApplicationName("CommerceAnalytics.Stores.v1");
        if (local && !string.IsNullOrWhiteSpace(builder.Configuration["StoreAccounts:KeyRingPath"]))
            keys.PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["StoreAccounts:KeyRingPath"]!));
        if (!local)
        {
            var path = builder.Configuration["StoreAccounts:KeyRingPath"];
            var cert = builder.Configuration["StoreAccounts:KeyCertificatePath"];
            var publicReg = builder.Configuration.GetValue("StoreAccounts:PublicRegistration", true);
            var invite = builder.Configuration["StoreAccounts:InviteCode"];
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(cert) || (!publicReg && (invite is null || invite.Length < 32)))
                throw new InvalidOperationException("Production requires a persistent encrypted key ring (and a strong invite code when PublicRegistration is disabled). See docs/operations/store-onboarding.md.");
            keys.PersistKeysToFileSystem(new DirectoryInfo(path)).ProtectKeysWithCertificate(
                X509CertificateLoader.LoadPkcs12FromFile(cert, builder.Configuration["StoreAccounts:KeyCertificatePassword"]));
            services.AddHostedService<StoreRuntimeRoleGuard>();
        }
        services.AddDbContext<AccountDbContext>(o => o.UseNpgsql(connectionString));
        services.Configure<PasswordHasherOptions>(o => o.IterationCount = 220_000);
        services.AddScoped<RefreshTokenReplayStore>();
        services.AddScoped<AccountRecoveryService>();
        services.AddScoped<IAccountIdentityOperations, AccountIdentityOperations>();
        services.AddScoped<AccountEmailComposer>();
        services.AddScoped<EmailOutboxDispatcher>();
        services.AddHttpClient<ITransactionalEmailTransport, ResendEmailTransport>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler(sp => new OutboundTelemetryHandler("resend", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()));
        services.AddOptions<AccountMailOptions>().Configure(o =>
        { if (builder.Environment.IsEnvironment("Testing")) o.WorkerEnabled = false; })
            .Bind(builder.Configuration.GetSection(AccountMailOptions.Section))
            .Validate(o => AccountMailOptions.IsValid(o, local), "Invalid account email transport or trusted link origin. See docs/operations/account-email.md.")
            .ValidateOnStart();
        services.AddHostedService<AccountEmailWorker>();
        services.AddIdentityApiEndpoints<StoreUser>(o =>
        {
            o.SignIn.RequireConfirmedEmail = true;
            o.Tokens.EmailConfirmationTokenProvider = "CommerceConfirmation";
            o.Tokens.PasswordResetTokenProvider = "CommerceRecovery";
            o.Password.RequiredLength = 12; o.Password.RequireDigit = false;
            o.Password.RequireLowercase = false; o.Password.RequireUppercase = false; o.Password.RequireNonAlphanumeric = false;
            o.User.RequireUniqueEmail = true;
            o.Lockout.MaxFailedAccessAttempts = 5; o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddEntityFrameworkStores<AccountDbContext>()
          .AddTokenProvider<ConfirmationTokenProvider>("CommerceConfirmation")
          .AddTokenProvider<RecoveryTokenProvider>("CommerceRecovery");
        services.Configure<BearerTokenOptions>(IdentityConstants.BearerScheme, o =>
        { o.BearerTokenExpiration = TimeSpan.FromMinutes(10); o.RefreshTokenExpiration = TimeSpan.FromDays(7); });
        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = local ? "Commerce.Session" : "__Host-Commerce.Session";
            o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = local ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
        });
        services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = local ? "Commerce.Csrf" : "__Host-Commerce.Csrf";
            o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = local ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });
        services.AddAuthorization();
        services.AddScoped<IStoreRepository, StoreRepository>();
        services.AddScoped<StoreService>();
        services.AddScoped<ISubscriptionService, SubscriptionService>();
        services.AddScoped<IPaymentIntentService, PaymentIntentService>();
        if (!builder.Environment.IsEnvironment("Testing"))
            services.AddHostedService<BillingCleanupWorker>();
        services.AddOptions<PaddleOptions>().Bind(builder.Configuration.GetSection(PaddleOptions.Section));
        services.AddScoped<PaddleWebhookProcessor>();
        services.AddScoped<StoreConnectionService>();
        services.AddScoped<ISalesPlatformCatalog, SalesPlatformCatalog>();
        services.AddScoped<ShopifyConnectionFlow>();
        services.AddScoped<IShopifyConnectionFlow>(p => p.GetRequiredService<ShopifyConnectionFlow>());
        services.AddScoped<ShopifyOrderReader>();
        services.AddScoped<IShopifyOrderReader>(p => p.GetRequiredService<ShopifyOrderReader>());
        services.AddScoped<ShopifyTestOrderPreview>();
        services.AddScoped<ShopifyConnectionRepository>();
        services.AddScoped<ShopifyPrivacyRules>();
        services.AddScoped<ShopifyPrivacyProbe>();
        services.AddScoped<ShopifyPrivacyService>();
        services.AddHostedService<ShopifyPrivacyWorker>();
        services.AddScoped<IShopifyWebhookInbox,ShopifyWebhookInbox>();
        services.AddScoped<IAutomaticRefreshRepository, ShopifyAutomaticRefreshRepository>();
        services.AddOptions<ShopifyOptions>().Configure(o => { if (builder.Environment.IsEnvironment("Testing")) { o.MaintenanceEnabled=false; o.PrivacyWorkerEnabled=false; } })
            .Bind(builder.Configuration.GetSection(ShopifyOptions.Section))
            .Validate(o => ShopifyOptions.IsValid(o,local), "Shopify bağlantı ayarları geçersiz. docs/operations/shopify-connection.md belgesini incele.")
            .ValidateOnStart();
        services.AddHttpClient<IShopifyGateway, ShopifyGateway>(client => client.Timeout=Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(5),MaxResponseHeadersLength=16,
              MaxConnectionsPerServer=8,PooledConnectionLifetime=TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("shopify", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_=>true);
        services.AddHttpClient<IShopifyOrdersGateway, ShopifyGateway>(client => client.Timeout=Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(5),MaxResponseHeadersLength=16,
              MaxConnectionsPerServer=8,PooledConnectionLifetime=TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("shopify", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_=>true);
        services.AddHostedService<ShopifyMaintenanceWorker>();
        services.AddOptions<TrendyolOptions>().Bind(builder.Configuration.GetSection(TrendyolOptions.Section));
        services.AddScoped<ITrendyolConnectionService, TrendyolConnectionService>();
        services.AddHttpClient<ITrendyolGateway, TrendyolGateway>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), MaxConnectionsPerServer = 8, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("trendyol", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_ => true);
        services.AddOptions<WooCommerceOptions>().Bind(builder.Configuration.GetSection(WooCommerceOptions.Section));
        services.AddScoped<IWooCommerceConnectionService, WooCommerceConnectionService>();
        services.AddHttpClient<IWooCommerceGateway, WooCommerceGateway>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), MaxConnectionsPerServer = 8, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("woocommerce", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_ => true);
        services.AddOptions<IkasOptions>().Bind(builder.Configuration.GetSection(IkasOptions.Section));
        services.AddScoped<IIkasConnectionService, IkasConnectionService>();
        services.AddHttpClient<IIkasGateway, IkasGateway>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), MaxConnectionsPerServer = 8, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("ikas", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_ => true);
        services.AddOptions<HepsiburadaOptions>().Bind(builder.Configuration.GetSection(HepsiburadaOptions.Section));
        services.AddScoped<IHepsiburadaConnectionService, HepsiburadaConnectionService>();
        services.AddHttpClient<IHepsiburadaGateway, HepsiburadaGateway>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), MaxConnectionsPerServer = 8, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("hepsiburada", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_ => true);
        services.AddOptions<EtsyOptions>().Bind(builder.Configuration.GetSection(EtsyOptions.Section));
        services.AddScoped<IEtsyConnectionService, EtsyConnectionService>();
        services.AddHttpClient<IEtsyGateway, EtsyGateway>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), MaxConnectionsPerServer = 8, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            .AddHttpMessageHandler(sp => new OutboundTelemetryHandler("etsy", sp.GetRequiredService<ObservabilityTracker>(), sp.GetRequiredService<ILogger<OutboundTelemetryHandler>>()))
            .RedactLoggedHeaders(_ => true);
        services.AddScoped<CsvImportService>();
        services.AddScoped<ImportJobService>();
        services.AddScoped<ImportJobRepository>();
        services.AddScoped<IImportJobRepository>(p => p.GetRequiredService<ImportJobRepository>());
        services.AddScoped<IShopifyReportPreparation>(p => p.GetRequiredService<ImportJobRepository>());
        services.AddScoped<IImportDispatchQueue, ImportDispatchQueue>();
        services.AddScoped<ImportJobDispatcher>();
        services.AddOptions<ImportJobOptions>().Configure(o =>
            { if (builder.Environment.IsEnvironment("Testing")) o.WorkerEnabled = false; })
            .Bind(builder.Configuration.GetSection(ImportJobOptions.Section))
            .Validate(o => local || o.WorkerEnabled, "Aktarım işçisi üretimde açık olmalı.")
            .ValidateOnStart();
        services.AddHostedService<ImportJobWorker>();
        services.AddScoped<ICsvMappingProfileRepository, CsvMappingProfileRepository>();
        services.AddSingleton<ICsvTableReader, CsvTableReader>();
        services.AddSingleton<ISalesCsvMapper, SalesCsvMapper>();
        services.AddSingleton<ISalesCsvParser, SalesCsvParser>();
        services.AddSingleton<IImportPreviewCache, ImportPreviewCache>();
        var trustedProxies = builder.Configuration.GetSection("StoreAccounts:TrustedProxies").Get<string[]>() ?? [];
        if (trustedProxies.Length > 0)
        {
            services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.ForwardLimit = 1;
                o.KnownProxies.Clear();
                o.KnownIPNetworks.Clear();
                foreach (var entry in trustedProxies)
                {
                    if (System.Net.IPNetwork.TryParse(entry, out var network)) o.KnownIPNetworks.Add(network);
                    else if (IPAddress.TryParse(entry, out var address)) o.KnownProxies.Add(address);
                    else throw new InvalidOperationException($"Geçersiz StoreAccounts:TrustedProxies değeri: {entry}");
                }
            });
        }
        services.AddCors(o => o.AddPolicy("StoreClient", p =>
        {
            var origins = builder.Configuration.GetSection("StoreAccounts:AllowedOrigins").Get<string[]>() ??
                (local ? ["http://localhost:8081", "http://127.0.0.1:8081"] : []);
            foreach (var origin in origins)
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var u) || (!local && u.Scheme != "https") || u.PathAndQuery != "/" || u.UserInfo.Length > 0)
                    throw new InvalidOperationException("Store client origins must be explicit HTTPS origins.");
            p.WithOrigins(origins).WithMethods("GET", "POST", "PUT", "DELETE")
                .WithHeaders("Content-Type", "Authorization", "X-CSRF-TOKEN").AllowCredentials();
        }));
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.OnRejected = async (c, ct) =>
            {
                c.HttpContext.Response.Headers.RetryAfter = "60";
                await c.HttpContext.Response.WriteAsJsonAsync(new { code = "rate_limit", title = "Çok fazla istek. Bir dakika sonra tekrar deneyin." }, ct);
            };
            o.AddPolicy("StoreAuth", c => RateLimitPartition.GetFixedWindowLimiter(
                c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("PrivacyWrite", c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("StoreUpload", c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("StoreConnect", c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("ShopifyWebhook", _ => RateLimitPartition.GetConcurrencyLimiter("shopify-webhooks", _ => new ConcurrencyLimiterOptions { PermitLimit=16,QueueLimit=0 }));
            o.AddPolicy("ShopifyCallback", c => RateLimitPartition.GetFixedWindowLimiter(
                c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("ImportJobWrite", c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("StoreInspect", c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("AccountRecovery", c => RateLimitPartition.GetFixedWindowLimiter(
                c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 4, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("StoreRead", c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }

    public static void UseStorePlatform(this WebApplication app)
    {
        if (!Enabled(app.Configuration)) return;
        if ((app.Configuration.GetSection("StoreAccounts:TrustedProxies").Get<string[]>() ?? []).Length > 0)
            app.UseForwardedHeaders();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api/account") && !context.Request.Path.StartsWithSegments("/api/stores"))
            { await next(context); return; }
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            var bodyLimit = context.GetEndpoint()?.Metadata.GetMetadata<CsvUploadBodyLimit>()?.MaxBytes ??
                (context.Request.ContentType?.StartsWith("text/csv", StringComparison.OrdinalIgnoreCase) == true ? StoreService.MaxBytes : 16_384);
            if (context.Request.ContentLength > bodyLimit)
            { context.Response.StatusCode = 413; return; }
            var maxBody = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (maxBody is { IsReadOnly: false }) maxBody.MaxRequestBodySize = bodyLimit;
            var local = (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")) &&
                context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
            if (!context.Request.IsHttps && !local)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { code = "https_required", title = "Hesap ve mağaza işlemleri HTTPS bağlantısı gerektirir." }); return;
            }
            if (context.User.Identity?.IsAuthenticated == true)
            {
                var manager = context.RequestServices.GetRequiredService<SignInManager<StoreUser>>();
                if (await manager.ValidateSecurityStampAsync(context.User) is not { EmailConfirmed: true })
                {
                    if (context.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is not null)
                    { context.Response.StatusCode = 401; return; }
                    // Public recovery/login must remain usable after password reset or revocation.
                    context.User = new ClaimsPrincipal(new ClaimsIdentity());
                    if (context.Request.Cookies.Keys.Any(k => k.EndsWith("Commerce.Session", StringComparison.Ordinal)))
                        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                }
            }
            if (context.Request.Method is not ("GET" or "HEAD" or "OPTIONS") &&
                (context.Request.Cookies.Keys.Any(k => k.EndsWith("Commerce.Session", StringComparison.Ordinal)) ||
                 context.Request.Headers.Origin.Count > 0 || context.Request.Query["useCookies"] == "true"))
            {
                try { await context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Antiforgery.IAntiforgery>().ValidateRequestAsync(context); }
                catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
                { context.Response.StatusCode = 403; await context.Response.WriteAsJsonAsync(new { code = "csrf", title = "Oturum doğrulanamadı. Sayfayı yenileyin." }); return; }
            }
            try { await next(context); }
            catch (StoreFlowException ex)
            { context.Response.StatusCode = ex.Status; await context.Response.WriteAsJsonAsync(new { code = ex.Code, title = ex.Message }); }
            catch (AccountActionException ex)
            { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { code = "account_action", title = ex.Message }); }
            catch (BadHttpRequestException ex) when (ex.StatusCode is 400 or 413)
            { context.Response.StatusCode = ex.StatusCode; await context.Response.WriteAsJsonAsync(new { code = "invalid_body", title = "İstek gövdesi okunamadı veya boyut sınırını aştı." }); }
        });
        app.UseAuthorization();
    }
}

