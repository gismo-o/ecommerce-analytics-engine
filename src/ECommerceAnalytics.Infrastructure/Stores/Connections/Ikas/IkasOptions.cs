namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Ikas;

public sealed class IkasOptions
{
    public const string Section = "Ikas";
    public bool Enabled { get; set; } = true;
    public string GraphQlUrl { get; set; } = "https://api.myikas.com/api/v1/admin/graphql";
}
