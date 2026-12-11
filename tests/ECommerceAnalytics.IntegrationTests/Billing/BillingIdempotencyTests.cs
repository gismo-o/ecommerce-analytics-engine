using System.Security.Cryptography;
using System.Text;
using Dapper;
using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Infrastructure.Billing;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Billing;

public sealed class BillingIdempotencyTests : IAsyncLifetime
{
    private const string WebhookSecret = "pdl_ntfset_integration_secret_789";
    private string _connection = "";
    private DatabaseConnectionFactory _factory = null!;
    private readonly string _ownerId = $"billing-idem-{Guid.NewGuid():N}";
    private readonly string _otherOwnerId = $"billing-other-{Guid.NewGuid():N}";

    public Task InitializeAsync()
    {
        _connection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb")
            ?? throw new InvalidOperationException("Test connection required.");
        if (new NpgsqlConnectionStringBuilder(_connection).Database != "ecommerce_analytics_tests")
            throw new InvalidOperationException("Isolated test database required.");

        _factory = new DatabaseConnectionFactory(_connection);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var owner in new[] { _ownerId, _otherOwnerId })
        {
            await using var c = await _factory.OpenConnectionAsync(CancellationToken.None);
            await using var tx = await c.BeginTransactionAsync();
            await c.ExecuteAsync("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId = owner }, tx);
            await c.ExecuteAsync("DELETE FROM commerce.payment_intents WHERE owner_id = @ownerId;", new { ownerId = owner }, tx);
            await c.ExecuteAsync("DELETE FROM commerce.idempotency_keys WHERE owner_id = @ownerId;", new { ownerId = owner }, tx);
            await c.ExecuteAsync("DELETE FROM commerce.account_subscriptions WHERE owner_id = @ownerId;", new { ownerId = owner }, tx);
            await c.ExecuteAsync("DELETE FROM commerce.billing_webhook_events WHERE owner_id = @ownerId;", new { ownerId = owner }, tx);
            await tx.CommitAsync();
        }
    }

    private static IOptions<PaddleOptions> TestOptions() => Options.Create(new PaddleOptions
    {
        Enabled = true,
        WebhookSecret = WebhookSecret,
        ProPriceId = "pri_pro_monthly",
        BusinessPriceId = "pri_biz_monthly",
        ProCheckoutUrl = "https://checkout.paddle.test/pro",
        BusinessCheckoutUrl = "https://checkout.paddle.test/business"
    });

    private static string Sign(string rawBody)
    {
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(WebhookSecret), Encoding.UTF8.GetBytes($"{ts}:{rawBody}"));
        return $"ts={ts};h1={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    [Fact]
    public async Task Duplicate_checkout_intent_with_same_idempotency_key_returns_single_intent_and_blocks_payload_mismatch()
    {
        var service = new PaymentIntentService(_factory, TestOptions());
        var key = $"checkout_pro_{Guid.NewGuid():N}";

        var first = await service.CreateOrReplayAsync(_ownerId, key, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Created, first.Outcome);
        Assert.NotNull(first.Intent);
        Assert.Equal("pending", first.Intent!.Status);

        // Ağ kesintisi sonrası aynı anahtarla 2. tık: yeni kayıt oluşturmaz, aynı intent'i döner.
        var replay = await service.CreateOrReplayAsync(_ownerId, key, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Replayed, replay.Outcome);
        Assert.Equal(first.Intent.Id, replay.Intent!.Id);

        // Aynı anahtarla farklı plan (business) gönderilirse 409 Conflict döner.
        var mismatch = await service.CreateOrReplayAsync(_ownerId, key, "business", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.ConflictPayloadMismatch, mismatch.Outcome);

        // Veritabanında yalnızca 1 adet payment_intent oluştuğunu doğrula.
        await using var c = await _factory.OpenConnectionAsync(CancellationToken.None);
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId = _ownerId }, tx);
        var count = await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.payment_intents WHERE owner_id = @ownerId;", new { ownerId = _ownerId }, tx);
        await tx.CommitAsync();
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Paddle_webhook_deduplicates_event_id_blocks_out_of_order_and_marks_payment_intent_succeeded()
    {
        var intentService = new PaymentIntentService(_factory, TestOptions());
        var processor = new PaddleWebhookProcessor(_factory, TestOptions());

        // 1. Kullanıcı Pro için ödeme niyeti başlatır.
        var intentKey = $"checkout_pro_{Guid.NewGuid():N}";
        var created = await intentService.CreateOrReplayAsync(_ownerId, intentKey, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Created, created.Outcome);

        // 2. Paddle t=10:05'te subscription.activated gönderir.
        var activatedEventId = $"evt_act_{Guid.NewGuid():N}";
        var activatedJson = $$"""
        {
          "event_id": "{{activatedEventId}}",
          "event_type": "subscription.activated",
          "occurred_at": "2026-12-11T10:05:00Z",
          "data": {
            "id": "sub_idem_1",
            "customer_id": "ctm_idem_1",
            "status": "active",
            "custom_data": { "owner_id": "{{_ownerId}}" },
            "current_billing_period": { "ends_at": "2027-01-11T10:05:00Z" },
            "items": [ { "price": { "id": "pri_pro_monthly" } } ]
          }
        }
        """;

        var r1 = await processor.ProcessWithOutcomeAsync(Sign(activatedJson), activatedJson, CancellationToken.None);
        Assert.Equal(WebhookProcessOutcome.Processed, r1);

        // Ödeme niyetinin pending -> succeeded durumuna geçtiğini doğrula.
        var updatedIntent = await intentService.GetAsync(_ownerId, created.Intent!.Id, CancellationToken.None);
        Assert.Equal("succeeded", updatedIntent!.Status);

        // 3. Paddle aynı event_id'yi tekrar gönderir -> DuplicateIgnored.
        var r2 = await processor.ProcessWithOutcomeAsync(Sign(activatedJson), activatedJson, CancellationToken.None);
        Assert.Equal(WebhookProcessOutcome.DuplicateIgnored, r2);

        // 4. t=10:10'da iptal gelir -> Processed (status = cancelled).
        var canceledEventId = $"evt_can_{Guid.NewGuid():N}";
        var canceledJson = $$"""
        {
          "event_id": "{{canceledEventId}}",
          "event_type": "subscription.canceled",
          "occurred_at": "2026-12-11T10:10:00Z",
          "data": {
            "id": "sub_idem_1",
            "customer_id": "ctm_idem_1",
            "status": "canceled",
            "custom_data": { "owner_id": "{{_ownerId}}" },
            "items": [ { "price": { "id": "pri_pro_monthly" } } ]
          }
        }
        """;
        var r3 = await processor.ProcessWithOutcomeAsync(Sign(canceledJson), canceledJson, CancellationToken.None);
        Assert.Equal(WebhookProcessOutcome.Processed, r3);

        // 5. Ağ gecikmesiyle daha eski bir t=10:07 aktivasyon olayı (farklı event_id) gelir -> IgnoredOutOfOrder!
        var staleEventId = $"evt_stale_{Guid.NewGuid():N}";
        var staleJson = $$"""
        {
          "event_id": "{{staleEventId}}",
          "event_type": "subscription.updated",
          "occurred_at": "2026-12-11T10:07:00Z",
          "data": {
            "id": "sub_idem_1",
            "customer_id": "ctm_idem_1",
            "status": "active",
            "custom_data": { "owner_id": "{{_ownerId}}" },
            "items": [ { "price": { "id": "pri_pro_monthly" } } ]
          }
        }
        """;
        var r4 = await processor.ProcessWithOutcomeAsync(Sign(staleJson), staleJson, CancellationToken.None);
        Assert.Equal(WebhookProcessOutcome.IgnoredOutOfOrder, r4);

        // Abonelik hâlâ cancelled kalmalı (eski olay ezmemiş olmalı).
        var subService = new SubscriptionService(_factory);
        var view = await subService.GetAsync(_ownerId, CancellationToken.None);
        Assert.Equal("cancelled", view.Status);
        Assert.Equal("free", view.PlanCode);
    }

    [Fact]
    public async Task Stale_in_progress_idempotency_key_is_recovered_while_fresh_in_progress_returns_conflict()
    {
        var service = new PaymentIntentService(_factory, TestOptions());
        var freshKey = $"checkout_fresh_{Guid.NewGuid():N}";
        var staleKey = $"checkout_stale_{Guid.NewGuid():N}";
        var hash = PaymentIntentService.ComputeRequestHash("pro", PlanCatalog.Pro.MonthlyPriceTry * 100L, "TRY");
        var now = DateTimeOffset.UtcNow;

        await using (var c = await _factory.OpenConnectionAsync(CancellationToken.None))
        await using (var tx = await c.BeginTransactionAsync())
        {
            await c.ExecuteAsync("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId = _ownerId }, tx);
            await c.ExecuteAsync("""
                INSERT INTO commerce.idempotency_keys
                    (owner_id, idempotency_key, endpoint, request_hash, status, created_at, updated_at, expires_at)
                VALUES
                    (@ownerId, @freshKey, 'POST /api/billing/checkout-intents', @hash, 'in_progress', @now, @now, @exp),
                    (@ownerId, @staleKey, 'POST /api/billing/checkout-intents', @hash, 'in_progress', @staleTime, @staleTime, @exp);
                """,
                new
                {
                    ownerId = _ownerId,
                    freshKey,
                    staleKey,
                    hash,
                    now,
                    staleTime = now.AddMinutes(-5),
                    exp = now.AddHours(24)
                }, tx);
            await tx.CommitAsync();
        }

        // Taze (< 2 dk) in_progress kaydı eşzamanlı istek olarak reddedilmelidir.
        var freshRes = await service.CreateOrReplayAsync(_ownerId, freshKey, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.ConflictInProgress, freshRes.Outcome);

        // 5 dakikadır yetim kalmış (> 2 dk) in_progress kaydı güvenle kurtarılıp tamamlanmalıdır.
        var staleRes = await service.CreateOrReplayAsync(_ownerId, staleKey, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Created, staleRes.Outcome);
        Assert.NotNull(staleRes.Intent);
        Assert.Equal("pending", staleRes.Intent!.Status);

        // Sonraki tekrar deneme artık Replayed dönmelidir.
        var replayRes = await service.CreateOrReplayAsync(_ownerId, staleKey, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Replayed, replayRes.Outcome);
        Assert.Equal(staleRes.Intent.Id, replayRes.Intent!.Id);
    }

    [Fact]
    public async Task Cross_tenant_user_cannot_read_other_users_payment_intent_or_collide_on_idempotency_key()
    {
        var service = new PaymentIntentService(_factory, TestOptions());
        var sharedKey = $"checkout_shared_{Guid.NewGuid():N}";

        // Kullanıcı A ödeme niyeti oluşturur.
        var intentA = await service.CreateOrReplayAsync(_ownerId, sharedKey, "pro", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Created, intentA.Outcome);
        Assert.NotNull(intentA.Intent);

        // Kullanıcı B, URL'deki intentId'yi değiştirerek Kullanıcı A'nın kaydını okumaya çalışır -> null (API'de 404).
        var stolen = await service.GetAsync(_otherOwnerId, intentA.Intent!.Id, CancellationToken.None);
        Assert.Null(stolen);

        // Kullanıcı B, Kullanıcı A ile birebir aynı Idempotency-Key değerini kendi hesabında güvenle kullanabilir.
        var intentB = await service.CreateOrReplayAsync(_otherOwnerId, sharedKey, "business", CancellationToken.None);
        Assert.Equal(CheckoutIntentOutcome.Created, intentB.Outcome);
        Assert.NotNull(intentB.Intent);
        Assert.NotEqual(intentA.Intent.Id, intentB.Intent!.Id);
        Assert.Equal("business", intentB.Intent.PlanCode);

        // Kullanıcı A hâlâ yalnızca kendi 'pro' kaydını görür.
        var ownedA = await service.GetAsync(_ownerId, intentA.Intent.Id, CancellationToken.None);
        Assert.NotNull(ownedA);
        Assert.Equal("pro", ownedA!.PlanCode);
    }
}
