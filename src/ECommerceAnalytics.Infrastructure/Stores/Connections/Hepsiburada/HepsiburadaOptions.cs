namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Hepsiburada;

public sealed class HepsiburadaOptions
{
    public const string Section = "Hepsiburada";
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://oms-external.hepsiburada.com";
}
