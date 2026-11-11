namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ShopifyPrivacySelector(string ShopId,string ShopDomain,string? CustomerId,string[] Orders,string? DataRequestId)
{ public override string ToString()=>nameof(ShopifyPrivacySelector); }
public sealed record ShopifyPrivacyNotice(string Kind,Guid DeliveryId,ShopifyPrivacySelector Selector)
{ public override string ToString()=>nameof(ShopifyPrivacyNotice); }
public sealed record PrivacyRequestView(Guid Id,string Kind,string Status,DateTime ReceivedAt,DateTime DueAt,DateTime? CompletedAt,string? Resolution);
public sealed record PrivacyAction(string Password,string Action);
public sealed record PrivacyLease(Guid Id,Guid StoreId,string OwnerId,Guid LeaseId,int Attempts);
public enum InstallationProbe { Active, Revoked, Disconnected, Changed, Unavailable }
