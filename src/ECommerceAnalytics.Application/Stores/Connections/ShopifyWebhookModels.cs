namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record LiveUpdatesState(bool Available, bool Enabled, bool Pending, DateTime? LastReceivedAt, DateTime? LastAppliedAt);
public sealed record SetLiveUpdates(bool Enabled);
public sealed record ShopifyWebhookNotice(string ShopDomain, string Topic, Guid DeliveryId, string Fingerprint);
public enum WebhookReceipt { Accepted, Duplicate, Ignored }
public interface IShopifyWebhookInbox
{
    Task<WebhookReceipt> ReceiveAsync(ShopifyWebhookNotice notice, CancellationToken ct);
    Task<LiveUpdatesState> SetAsync(string owner, Guid store, bool enabled, CancellationToken ct);
}
