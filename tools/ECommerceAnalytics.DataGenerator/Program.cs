using System.Diagnostics;
using ECommerceAnalytics.DataGenerator;
using Npgsql;
using NpgsqlTypes;

if (args.Length > 1)
{
    Console.Error.WriteLine("Kullanım: -- [small|medium|large]");
    return 1;
}

var connectionString = Environment.GetEnvironmentVariable(
    "ConnectionStrings__AnalyticsBenchmarkDb");

if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine(
        "ConnectionStrings__AnalyticsBenchmarkDb tanımlı değil.");
    return 1;
}

using var cancellation = new CancellationTokenSource();

Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

var token = cancellation.Token;

try
{
    var profile = DatasetProfile.FromName(
        args.Length == 0 ? "small" : args[0]);

    var builder = new NpgsqlConnectionStringBuilder(connectionString);

    if (!string.Equals(
        builder.Database,
        GenerationSettings.RequiredDatabase,
        StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "Üretici yalnızca ecommerce_analytics_benchmark " +
            "veritabanında çalışabilir.");
    }

    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync(token);

    await using var transaction =
        await connection.BeginTransactionAsync(token);

    // Aynı tabloların eş zamanlı değiştirilmesini engelle.
    await ExecuteAsync("""
        LOCK TABLE
            analytics.customers,
            analytics.categories,
            analytics.products,
            analytics.orders,
            analytics.order_items
        IN SHARE ROW EXCLUSIVE MODE;
        """);

    var initialCounts = await GetCountsAsync();

    if (initialCounts.Any(count => count != 0))
    {
        throw new InvalidOperationException(
            "Benchmark tabloları boş değil. Otomatik silme yapılmadı.");
    }

    var watch = Stopwatch.StartNew();
    var random = new Random(GenerationSettings.Seed);

    Console.WriteLine(
        $"Profil: {profile.Name}, seed: {GenerationSettings.Seed}, " +
        $"üretici: {GenerationSettings.GeneratorVersion}");

    var createdAt = GenerationSettings.StartUtc.AddYears(-1);

    // Kimlik kolonları COPY listesine dahil edilmez.
    // PostgreSQL kimlikleri kendisi üretir.
    await CopyAsync(
        "customers (customer_code, created_at)",
        async writer =>
        {
            for (var i = 0; i < profile.CustomerCount; i++)
            {
                await writer.StartRowAsync(token);
                await writer.WriteAsync(
                    Code("BENCH-C", i), NpgsqlDbType.Varchar, token);
                await writer.WriteAsync(
                    createdAt, NpgsqlDbType.TimestampTz, token);
            }
        });

    await CopyAsync(
        "categories (category_code, category_name, created_at)",
        async writer =>
        {
            for (var i = 0; i < profile.CategoryCount; i++)
            {
                await writer.StartRowAsync(token);
                await writer.WriteAsync(
                    Code("BENCH-CAT", i), NpgsqlDbType.Varchar, token);
                await writer.WriteAsync(
                    $"Category {i + 1}", NpgsqlDbType.Varchar, token);
                await writer.WriteAsync(
                    createdAt, NpgsqlDbType.TimestampTz, token);
            }
        });

    var customerIds = await ReadIdsAsync("""
        SELECT customer_id
        FROM analytics.customers
        ORDER BY customer_code;
        """);

    var categoryIds = await ReadIdsAsync("""
        SELECT category_id
        FROM analytics.categories
        ORDER BY category_code;
        """);

    // Ürün fiyatları rastgele üretim sırasından bağımsızdır.
    var prices = Enumerable.Range(0, profile.ProductCount)
        .Select(i => 10m + (i * 137L % 99_000) / 100m)
        .ToArray();

    await CopyAsync(
        """
        products (
            category_id, sku, product_name,
            current_price, is_active, created_at
        )
        """,
        async writer =>
        {
            for (var i = 0; i < profile.ProductCount; i++)
            {
                await writer.StartRowAsync(token);
                await writer.WriteAsync(
                    categoryIds[i % categoryIds.Length],
                    NpgsqlDbType.Bigint, token);
                await writer.WriteAsync(
                    Code("BENCH-P", i), NpgsqlDbType.Varchar, token);
                await writer.WriteAsync(
                    $"Product {i + 1}", NpgsqlDbType.Varchar, token);
                await writer.WriteAsync(
                    prices[i], NpgsqlDbType.Numeric, token);
                await writer.WriteAsync(
                    i % 10 != 0, NpgsqlDbType.Boolean, token);
                await writer.WriteAsync(
                    createdAt, NpgsqlDbType.TimestampTz, token);
            }
        });

    var productIds = await ReadIdsAsync("""
        SELECT product_id
        FROM analytics.products
        ORDER BY sku;
        """);

    long expectedItems = 0;
    long expectedCompleted = 0;
    decimal expectedRevenue = 0;

    var rangeSeconds = (long)(
        GenerationSettings.EndUtc - GenerationSettings.StartUtc
    ).TotalSeconds;

    for (var offset = 0; offset < profile.OrderCount;
         offset += GenerationSettings.BatchSize)
    {
        var batchCount = Math.Min(
            GenerationSettings.BatchSize,
            profile.OrderCount - offset);

        var orders = new List<GeneratedOrder>(batchCount);

        for (var i = 0; i < batchCount; i++)
        {
            var customerId = customerIds[random.Next(customerIds.Length)];

            // Son saniyeyi ayır: completed_at her zaman ordered_at'tan sonra.
            var second = random.NextInt64(rangeSeconds - 1);

            var orderedAt =
                GenerationSettings.StartUtc.AddSeconds(second);

            var statusRoll = random.Next(100);

            var status = statusRoll < 80
                ? "completed"
                : statusRoll < 90 ? "pending" : "cancelled";

            DateTime? completedAt = null;

            if (status == "completed")
            {
                var maxDelay = Math.Min(
                    172_800L,
                    rangeSeconds - second - 1);

                completedAt = orderedAt.AddSeconds(
                    random.NextInt64(1, maxDelay + 1));

                expectedCompleted++;
            }

            var items = new List<GeneratedItem>();
            var itemCount = random.Next(1, 6);

            for (var line = 1; line <= itemCount; line++)
            {
                var productIndex = random.Next(productIds.Length);
                var quantity = random.Next(1, 6);
                var unitPrice = prices[productIndex];

                var discount = decimal.Round(
                    quantity * unitPrice * random.Next(0, 21) / 100m,
                    2,
                    MidpointRounding.AwayFromZero);

                items.Add(new GeneratedItem(
                    line,
                    productIds[productIndex],
                    quantity,
                    unitPrice,
                    discount));

                expectedItems++;

                if (status == "completed")
                {
                    expectedRevenue += quantity * unitPrice - discount;
                }
            }

            orders.Add(new GeneratedOrder(
                Code("BENCH-O", offset + i),
                customerId,
                status,
                orderedAt,
                completedAt,
                items));
        }

        await CopyAsync(
            """
            orders (
                order_number, customer_id, status,
                currency_code, ordered_at, completed_at
            )
            """,
            async writer =>
            {
                foreach (var order in orders)
                {
                    await writer.StartRowAsync(token);
                    await writer.WriteAsync(
                        order.Number, NpgsqlDbType.Varchar, token);
                    await writer.WriteAsync(
                        order.CustomerId, NpgsqlDbType.Bigint, token);
                    await writer.WriteAsync(
                        order.Status, NpgsqlDbType.Varchar, token);
                    await writer.WriteAsync(
                        "TRY", NpgsqlDbType.Varchar, token);
                    await writer.WriteAsync(
                        order.OrderedAt, NpgsqlDbType.TimestampTz, token);

                    if (order.CompletedAt is DateTime completed)
                    {
                        await writer.WriteAsync(
                            completed, NpgsqlDbType.TimestampTz, token);
                    }
                    else
                    {
                        await writer.WriteNullAsync(token);
                    }
                }
            });

        // Kodlar sıfır dolgulu olduğu için kod sırası üretim sırasıdır.
        var orderIds = await ReadIdsAsync(
            """
            SELECT order_id
            FROM analytics.orders
            WHERE order_number = ANY(@Codes)
            ORDER BY order_number;
            """,
            orders.Select(order => order.Number).ToArray());

        if (orderIds.Length != orders.Count)
        {
            throw new InvalidOperationException(
                "Sipariş kimlik eşlemesi eksik.");
        }

        await CopyAsync(
            """
            order_items (
                order_id, line_number, product_id,
                quantity, unit_price, discount_amount
            )
            """,
            async writer =>
            {
                for (var i = 0; i < orders.Count; i++)
                {
                    foreach (var item in orders[i].Items)
                    {
                        await writer.StartRowAsync(token);
                        await writer.WriteAsync(
                            orderIds[i], NpgsqlDbType.Bigint, token);
                        await writer.WriteAsync(
                            item.Line, NpgsqlDbType.Integer, token);
                        await writer.WriteAsync(
                            item.ProductId, NpgsqlDbType.Bigint, token);
                        await writer.WriteAsync(
                            item.Quantity, NpgsqlDbType.Integer, token);
                        await writer.WriteAsync(
                            item.UnitPrice, NpgsqlDbType.Numeric, token);
                        await writer.WriteAsync(
                            item.Discount, NpgsqlDbType.Numeric, token);
                    }
                }
            });

        Console.WriteLine(
            $"Sipariş: {offset + batchCount:N0}/{profile.OrderCount:N0}");
    }

    // Commit öncesinde kayıt sayılarını doğrula.
    var counts = await GetCountsAsync();

    long[] expectedCounts =
    [
        profile.CustomerCount,
        profile.CategoryCount,
        profile.ProductCount,
        profile.OrderCount,
        expectedItems
    ];

    if (!counts.SequenceEqual(expectedCounts))
    {
        throw new InvalidOperationException(
            "Üretilen kayıt sayıları beklenen değerlerle uyuşmuyor.");
    }

    await using (var check = new NpgsqlCommand("""
        SELECT
            COUNT(DISTINCT o.order_id),
            COALESCE(
                SUM(oi.quantity * oi.unit_price - oi.discount_amount),
                0
            )
        FROM analytics.orders o
        JOIN analytics.order_items oi ON oi.order_id = o.order_id
        WHERE o.status = 'completed';
        """, connection, transaction))
    {
        await using var reader = await check.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);

        if (reader.GetInt64(0) != expectedCompleted ||
            reader.GetDecimal(1) != expectedRevenue)
        {
            throw new InvalidOperationException(
                "Tamamlanmış sipariş veya gelir doğrulaması başarısız.");
        }
    }

    await transaction.CommitAsync(token);
    watch.Stop();

    Console.WriteLine("BAŞARILI: Veri yüklendi ve doğrulandı.");
    Console.WriteLine($"Sipariş kalemi: {expectedItems:N0}");
    Console.WriteLine($"Tamamlanmış sipariş: {expectedCompleted:N0}");
    Console.WriteLine($"Tamamlanmış satış geliri: {expectedRevenue:N2} TRY");
    Console.WriteLine($"Yükleme ve doğrulama süresi: {watch.Elapsed}");

    return 0;

    async Task ExecuteAsync(string sql)
    {
        await using var command =
            new NpgsqlCommand(sql, connection, transaction);

        await command.ExecuteNonQueryAsync(token);
    }

    async Task<long[]> GetCountsAsync()
    {
        await using var command = new NpgsqlCommand("""
            SELECT
                (SELECT COUNT(*) FROM analytics.customers),
                (SELECT COUNT(*) FROM analytics.categories),
                (SELECT COUNT(*) FROM analytics.products),
                (SELECT COUNT(*) FROM analytics.orders),
                (SELECT COUNT(*) FROM analytics.order_items);
            """, connection, transaction);

        await using var reader = await command.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);

        return Enumerable.Range(0, 5)
            .Select(reader.GetInt64)
            .ToArray();
    }

    async Task<long[]> ReadIdsAsync(string sql, string[]? codes = null)
    {
        await using var command =
            new NpgsqlCommand(sql, connection, transaction);

        if (codes is not null)
        {
            command.Parameters.AddWithValue(
                "Codes",
                NpgsqlDbType.Array | NpgsqlDbType.Text,
                codes);
        }

        var ids = new List<long>();

        await using var reader = await command.ExecuteReaderAsync(token);

        while (await reader.ReadAsync(token))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids.ToArray();
    }

    async Task CopyAsync(
        string target,
        Func<NpgsqlBinaryImporter, Task> writeRows)
    {
        await using var writer = await connection.BeginBinaryImportAsync(
            $"COPY analytics.{target} FROM STDIN (FORMAT BINARY)",
            token);

        // Büyük profillerde her COPY işlemi için üst süre sınırı.
        writer.Timeout = TimeSpan.FromMinutes(5);

        await writeRows(writer);
        await writer.CompleteAsync(token);
    }
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine(
        "Üretim iptal edildi. Commit edilmemiş değişiklikler geri alındı.");
    return 1;
}
catch (Exception exception)
{
    Console.Error.WriteLine("Veri üretimi başarısız.");
    Console.Error.WriteLine(exception.Message);
    return 1;
}

static string Code(string prefix, int index) =>
    $"{prefix}-{index + 1:D10}";

internal sealed record GeneratedOrder(
    string Number,
    long CustomerId,
    string Status,
    DateTime OrderedAt,
    DateTime? CompletedAt,
    IReadOnlyList<GeneratedItem> Items);

internal sealed record GeneratedItem(
    int Line,
    long ProductId,
    int Quantity,
    decimal UnitPrice,
    decimal Discount);