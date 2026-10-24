using System.Reflection;
using DbUp;

var connectionString =
    Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsDb");

if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine(
        "Veritabanı bağlantı ayarı eksik. " +
        "ConnectionStrings__AnalyticsDb environment değişkenini tanımlayın.");

    return 1;
}

try
{
    var assembly = Assembly.GetExecutingAssembly();

    var migrationResources = assembly.GetManifestResourceNames()
        .Where(name =>
            name.StartsWith("Migrations.", StringComparison.Ordinal) &&
            name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        .ToArray();

    if (migrationResources.Length == 0)
    {
        Console.Error.WriteLine(
            "Uygulamaya gömülü SQL migration dosyası bulunamadı.");

        return 1;
    }

    var upgrader = DeployChanges.To
        .PostgresqlDatabase(connectionString)
        .WithScriptsEmbeddedInAssembly(
            assembly,
            name => migrationResources.Contains(name))
        .JournalToPostgresqlTable("public", "schema_versions")
        .WithTransactionPerScript()
        .LogToConsole()
        .Build();

    Console.WriteLine("Migration işlemi başlatılıyor...");

    var result = upgrader.PerformUpgrade();

    if (!result.Successful)
    {
        Console.Error.WriteLine("Migration işlemi başarısız oldu.");
        Console.Error.WriteLine(result.Error);

        return 1;
    }

    Console.WriteLine("Migration işlemi başarıyla tamamlandı.");

    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine("Migration çalıştırıcısında hata oluştu.");
    Console.Error.WriteLine(exception.Message);

    return 1;
}