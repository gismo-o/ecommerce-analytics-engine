namespace ECommerceAnalytics.Application.Stores.Importing;

public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows, string Delimiter);
public sealed record CsvInspection(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Samples, int RowCount,
    string Delimiter, IReadOnlyDictionary<string, string> SuggestedColumns,
    IReadOnlyDictionary<string, IReadOnlyList<string>> ColumnValues, CsvFormatDetection? Formats = null);
public sealed record CsvFormatDetection(IReadOnlyList<string> NumberCandidates, IReadOnlyList<string> DateCandidates,
    string? NumberFormat, string? DateFormat);
public sealed record CsvMappingDefinition(int Version, string Delimiter, string NumberFormat, string DateFormat,
    IReadOnlyList<string> ExpectedHeaders, IReadOnlyDictionary<string, string> Columns,
    IReadOnlyDictionary<string, string> StatusMappings, bool GenerateLineNumbers = false,
    bool AssumeZeroDiscounts = false, bool AssumeZeroRefunds = false, string? DefaultStatus = null);
public sealed record CsvMappingProfile(Guid Id, string Name, CsvMappingDefinition Definition, DateTimeOffset CreatedAt);
public sealed record CreateCsvMappingProfile(string Name, CsvMappingDefinition Definition);
public sealed record MappedCsvRequest(string ContentBase64, CsvMappingDefinition Definition);

public interface ICsvTableReader
{
    CsvTable Read(byte[] bytes, string delimiter, bool normalizeHeaders = true);
}
public interface ISalesCsvMapper
{
    CsvInspection Inspect(byte[] bytes, string delimiter);
    ParsedSales Parse(byte[] bytes, CsvMappingDefinition definition, string timeZone);
}
public interface ICsvMappingProfileRepository
{
    Task<IReadOnlyList<CsvMappingProfile>> ListAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<CsvMappingProfile> CreateAsync(string ownerId, Guid storeId, CreateCsvMappingProfile request, CancellationToken ct);
    Task<bool> DeleteAsync(string ownerId, Guid storeId, Guid profileId, CancellationToken ct);
}
