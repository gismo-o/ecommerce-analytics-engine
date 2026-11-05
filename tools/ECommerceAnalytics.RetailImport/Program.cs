using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Retail;
using ECommerceAnalytics.RetailImport;
using Npgsql;
using NpgsqlTypes;

var options = new Dictionary<string,string>(StringComparer.Ordinal);
if (args.Length % 2 != 0) { Console.Error.WriteLine("Use --file <xlsx> --database <name> [--export <json>]."); return 1; }
for(var i=0;i<args.Length;i+=2)
    if (args[i] is not ("--file" or "--database" or "--export") || !options.TryAdd(args[i],args[i+1])) return 1;
if (!options.TryGetValue("--file",out var path) || !options.TryGetValue("--database",out var database)) return 1;
var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsDb");
if (string.IsNullOrWhiteSpace(connectionString)) { Console.Error.WriteLine("ConnectionStrings__AnalyticsDb is required."); return 1; }
var settings = new NpgsqlConnectionStringBuilder(connectionString);
if (settings.Database != database || database is not ("ecommerce_analytics" or "ecommerce_analytics_tests" or "ecommerce_analytics_benchmark"))
{ Console.Error.WriteLine("Database must match the connection and a supported local database name."); return 1; }
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_,e) => { e.Cancel=true; cancellation.Cancel(); };
var ct=cancellation.Token;
var jsonOptions=new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented=true };
try
{
    await using (var source=File.OpenRead(path))
    {
        var digest=Convert.ToHexString(await SHA256.HashDataAsync(source,ct)).ToLowerInvariant();
        if (digest != RetailRules.SourceSha256) throw new InvalidDataException("Expected the original UCI Online Retail.xlsx SHA-256. No import performed.");
    }
    await using var connection=new NpgsqlConnection(connectionString);
    await connection.OpenAsync(ct);
    await using (var transaction=await connection.BeginTransactionAsync(ct))
    {
        await connection.ExecuteAsync(new CommandDefinition("SELECT pg_advisory_xact_lock(82490201)",transaction:transaction,cancellationToken:ct));
        var existing=await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT source_sha256 FROM retail.dataset WHERE dataset_id='uci-online-retail'",transaction:transaction,cancellationToken:ct));
        if (existing is not null)
        {
            if (existing != RetailRules.SourceSha256) throw new InvalidDataException("A different retail dataset is already installed.");
            var count=await connection.ExecuteScalarAsync<long>(new CommandDefinition("SELECT count(*) FROM retail.lines",transaction:transaction,cancellationToken:ct));
            if (count != RetailRules.SourceRows) throw new InvalidDataException("Existing retail data is incomplete; no automatic deletion performed.");
            Console.WriteLine("SKIP: Exact source already imported; existing rows retained.");
        }
        else
        {
            var seen=new HashSet<(string,string,string?,int,DateTime,decimal,string?,string)>();
            var counts=new SortedDictionary<string,int>();
            var rowCount=0;
            var missingCustomerRows=0;
            await using (var copy=await connection.BeginBinaryImportAsync("COPY retail.lines(source_row,invoice_no,stock_code,description,quantity,invoice_date,unit_price,customer_id,country,classification) FROM STDIN (FORMAT BINARY)",ct))
            {
                foreach(var line in XlsxSource.Read(path))
                {
                    ct.ThrowIfCancellationRequested();
                    var duplicate=!seen.Add((line.InvoiceNo,line.StockCode,line.Description,line.Quantity,line.InvoiceDate,line.UnitPrice,line.CustomerId,line.Country));
                    var classification=RetailRules.Classify(line,duplicate);
                    counts[classification]=counts.GetValueOrDefault(classification)+1;
                    await copy.StartRowAsync(ct);
                    await copy.WriteAsync(line.SourceRow,NpgsqlDbType.Integer,ct);
                    await copy.WriteAsync(line.InvoiceNo,NpgsqlDbType.Text,ct);
                    await copy.WriteAsync(line.StockCode,NpgsqlDbType.Text,ct);
                    if(line.Description is null) await copy.WriteNullAsync(ct); else await copy.WriteAsync(line.Description,NpgsqlDbType.Text,ct);
                    await copy.WriteAsync(line.Quantity,NpgsqlDbType.Integer,ct);
                    await copy.WriteAsync(line.InvoiceDate,NpgsqlDbType.Timestamp,ct);
                    await copy.WriteAsync(line.UnitPrice,NpgsqlDbType.Numeric,ct);
                    if(line.CustomerId is null) await copy.WriteNullAsync(ct); else await copy.WriteAsync(line.CustomerId,NpgsqlDbType.Text,ct);
                    await copy.WriteAsync(line.Country,NpgsqlDbType.Text,ct);
                    await copy.WriteAsync(classification,NpgsqlDbType.Text,ct);
                    rowCount++;
                    if(line.CustomerId is null) missingCustomerRows++;
                    if(rowCount%100000==0) Console.WriteLine($"Read {rowCount:N0}/{RetailRules.SourceRows:N0} source rows.");
                }
                if(rowCount != RetailRules.SourceRows) throw new InvalidDataException("Unexpected original source row count.");
                await copy.CompleteAsync(ct);
            }
            var metadata=JsonSerializer.Serialize(new {
                id="uci-online-retail",title="UCI Online Retail",currency="GBP",rulesVersion=RetailRules.Version,
                sourceUrl="https://archive.ics.uci.edu/dataset/352/online+retail",doi="10.24432/C5BW33",
                attribution="Chen, D. (2015). Online Retail. UCI Machine Learning Repository.",license="CC BY 4.0",
                sourceRows=rowCount,classifications=counts,missingCustomerRows,exactDuplicateRows=counts.GetValueOrDefault("duplicate"),
                startDate="2010-12-01",endDate="2011-12-10",dateBasis="source-local-unspecified",
                sourceSha256=RetailRules.SourceSha256,
                coverageNote="Historical sales. Source timestamps have no documented timezone. December 2011 ends on 9 December.",
                methodology="Merchandise only. Exact duplicates excluded from metrics; raw rows retained. Credit notes reduce net sales. Anonymous sales included in revenue, excluded from RFM/cohorts. Money rounded per line to GBP pence."
            },jsonOptions);
            await connection.ExecuteAsync(new CommandDefinition("INSERT INTO retail.dataset(dataset_id,source_sha256,rules_version,metadata) VALUES ('uci-online-retail',@Sha,@Version,@Metadata::jsonb)",new {Sha=RetailRules.SourceSha256,Version=RetailRules.Version,Metadata=metadata},transaction,cancellationToken:ct));
            using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Retail.Report.sql")!;
            using var reader=new StreamReader(stream);
            var sql=await reader.ReadToEndAsync(ct);
            var periods=new List<(string Period,DateTime Start,DateTime End)> {("all",new(2010,12,1),new(2011,12,10))};
            for(var start=new DateTime(2010,12,1);start<new DateTime(2011,12,10);start=start.AddMonths(1))
                periods.Add((start.ToString("yyyy-MM",CultureInfo.InvariantCulture),start,start.AddMonths(1)>new DateTime(2011,12,10)?new(2011,12,10):start.AddMonths(1)));
            foreach(var period in periods)
            {
                var report=await connection.QuerySingleAsync<string>(new CommandDefinition(sql,new {period.Period,StartDate=period.Start,EndDate=period.End},transaction,commandTimeout:180,cancellationToken:ct));
                await connection.ExecuteAsync(new CommandDefinition("INSERT INTO retail.report_snapshots(period,report) VALUES (@Period,@Report::jsonb)",new {period.Period,Report=report},transaction,cancellationToken:ct));
                Console.WriteLine($"Prepared report: {period.Period}");
            }
            Console.WriteLine("PASS: All original rows retained and all historical reports prepared.");
        }
        await transaction.CommitAsync(ct);
    }
    if(options.TryGetValue("--export",out var export))
    {
        var metadata=await connection.QuerySingleAsync<string>("SELECT (metadata || jsonb_build_object('importedAt',imported_at))::text FROM retail.dataset");
        var reports=(await connection.QueryAsync<(string Period,string Report)>("SELECT period,report::text FROM retail.report_snapshots ORDER BY period")).ToDictionary(r=>r.Period,r=>JsonSerializer.Deserialize<JsonElement>(r.Report));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(export))!);
        var payload=JsonSerializer.Serialize(new {metadata=JsonSerializer.Deserialize<JsonElement>(metadata),reports},jsonOptions);
        var temp=export+".tmp";
        await File.WriteAllTextAsync(temp,payload,ct);
        File.Move(temp,export,true);
        Console.WriteLine("PASS: Immutable mobile snapshot exported.");
    }
    return 0;
}
catch(OperationCanceledException) { Console.Error.WriteLine("Import cancelled. Uncommitted changes rolled back."); return 1; }
catch(Exception ex) { Console.Error.WriteLine($"Retail import failed ({ex.GetType().Name}): {ex.Message}"); return 1; }
