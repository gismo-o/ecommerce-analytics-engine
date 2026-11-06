using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Infrastructure.Stores.Importing;

namespace ECommerceAnalytics.Infrastructure.Stores;

public sealed class SalesCsvParser : ISalesCsvParser
{
    private readonly ICsvTableReader _reader;
    public SalesCsvParser() : this(new CsvTableReader()) { }
    public SalesCsvParser(ICsvTableReader reader) => _reader = reader;
    public ParsedSales Parse(byte[] bytes)
    {
        try
        {
            var table = _reader.Read(bytes, "comma", normalizeHeaders: false);
            if (string.Join(',', table.Headers) != StoreService.CsvHeader)
                return new([], [new(1, "header", "Başlıklar şablonla aynı sırada olmalıdır. Ek sütun kabul edilmez.")], 1);
            return CanonicalSalesValidator.Validate(table.Rows);
        }
        catch (StoreFlowException ex)
        { return new([], [new(0, "file", ex.Message)], 1); }
    }
}
