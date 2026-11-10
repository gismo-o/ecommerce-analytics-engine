using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.IntegrationTests.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores;

public sealed class CsvMappingEndpointTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private string _connection = "";
    private const string Password = "an isolated mapping test passphrase";
    public Task InitializeAsync()
    {
        _connection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb") ?? throw new InvalidOperationException("Yalıtılmış test veritabanı gereklidir.");
        if (new NpgsqlConnectionStringBuilder(_connection).Database != "ecommerce_analytics_tests") throw new InvalidOperationException("Yalnızca test veritabanı kullanılabilir.");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        { b.UseEnvironment("Testing"); b.UseSetting("ConnectionStrings:AnalyticsDb", _connection); b.UseSetting("StoreAccounts:Enabled", "true"); });
        return Task.CompletedTask;
    }
    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await using var c = new NpgsqlConnection(_connection); await c.OpenAsync();
        await using var cmd = c.CreateCommand(); cmd.CommandText = "DELETE FROM accounts.\"AspNetUsers\" WHERE \"Email\" LIKE @pattern";
        cmd.Parameters.AddWithValue("pattern", $"mapping-%-{_suffix}@example.test"); await cmd.ExecuteNonQueryAsync();
    }
    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
    private async Task<HttpClient> Login(string who = "a")
    {
        var client = Client(); var body = new { email = $"mapping-{who}-{_suffix}@example.test", password = Password };
        (await client.PostAsJsonAsync("/api/account/register", body)).EnsureSuccessStatusCode();
        await AccountMailTestHelper.ConfirmQueuedAsync(_factory, client, body.email);
        var tokens = await Body(await client.PostAsJsonAsync("/api/account/login", body));
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.GetProperty("accessToken").GetString()); return client;
    }
    private static byte[] Fixture(string name)
    {
        using var stream = typeof(CsvMappingEndpointTests).Assembly.GetManifestResourceStream(name)!;
        using var memory = new MemoryStream(); stream.CopyTo(memory); return memory.ToArray();
    }
    private static async Task<JsonElement> Body(HttpResponseMessage r, HttpStatusCode status = HttpStatusCode.OK)
    { Assert.Equal(status, r.StatusCode); return await r.Content.ReadFromJsonAsync<JsonElement>(); }
    private static async Task<string> StorePath(HttpClient client) => "/api/stores/" + (await Body(await client.PostAsJsonAsync("/api/stores/",
        new { name = "Eşleme testi", currency = "TRY", timeZone = "Europe/Istanbul" }), HttpStatusCode.Created)).GetProperty("id").GetString();
    private static ByteArrayContent Csv(byte[] bytes)
    { var content = new ByteArrayContent(bytes); content.Headers.ContentType = new MediaTypeHeaderValue("text/csv"); return content; }
    private static async Task<CsvMappingDefinition> Inspect(HttpClient client, string path, byte[] bytes, string locale = "invariant", string date = "iso")
    {
        var response = await client.PostAsync(path + "/imports/inspect", Csv(bytes)); response.EnsureSuccessStatusCode();
        var i = (await response.Content.ReadFromJsonAsync<CsvInspection>())!;
        Assert.NotNull(i.Formats);
        return new(1, i.Delimiter, locale, date, i.Headers, i.SuggestedColumns,
            new Dictionary<string, string> { ["paid"] = "paid", ["pending"] = "pending", ["cancelled"] = "cancelled", ["Ödendi"] = "paid", ["Bekliyor"] = "pending", ["İptal"] = "cancelled" });
    }
    private static Task<HttpResponseMessage> Preview(HttpClient c, string p, byte[] b, CsvMappingDefinition d) => c.PostAsJsonAsync(p + "/previews/mapped", new MappedCsvRequest(Convert.ToBase64String(b), d));
    private static async Task<JsonElement> Confirm(HttpClient c, string p, JsonElement preview) => await Body(await c.PostAsync(p + "/previews/" + preview.GetProperty("id").GetString() + "/confirm", null));

    [Fact]
    public async Task Three_csv_layouts_produce_identical_reports_and_one_snapshot()
    {
        using var client = await Login(); var path = await StorePath(client); var index = 0;
        foreach (var (file, locale, date) in new[] {
            ("MappingCanonical.csv", "invariant", "iso"), ("MappingTurkish.csv", "tr-TR", "dd.MM.yyyy HH:mm:ss"), ("MappingReordered.csv", "invariant", "iso") })
        {
            var bytes = Fixture(file);
            var inspectionResponse = await client.PostAsync(path + "/imports/inspect", Csv(bytes)); inspectionResponse.EnsureSuccessStatusCode();
            var inspection = (await inspectionResponse.Content.ReadFromJsonAsync<CsvInspection>())!;
            Assert.Equal(locale, inspection.Formats!.NumberFormat); Assert.Equal(date, inspection.Formats.DateFormat);
            var d = new CsvMappingDefinition(1, inspection.Delimiter, inspection.Formats.NumberFormat!, inspection.Formats.DateFormat!, inspection.Headers, inspection.SuggestedColumns,
                new Dictionary<string, string> { ["paid"] = "paid", ["pending"] = "pending", ["cancelled"] = "cancelled", ["Ödendi"] = "paid", ["Bekliyor"] = "pending", ["İptal"] = "cancelled" });
            var preview = await Body(await Preview(client, path, bytes, d));
            Assert.Equal(8, preview.GetProperty("rows").GetInt32()); Assert.Equal(5, preview.GetProperty("paidOrders").GetInt32());
            Assert.Equal(1220m, preview.GetProperty("grossSales").GetDecimal()); Assert.Equal(50m, preview.GetProperty("refunds").GetDecimal()); Assert.Equal(1170m, preview.GetProperty("netSales").GetDecimal());
            var published = await Confirm(client, path, preview);
            Assert.Equal(1, published.GetProperty("version").GetInt64()); Assert.Equal(index++ > 0, published.GetProperty("alreadyPublished").GetBoolean());
            var report = await client.GetFromJsonAsync<JsonElement>(path + "/reports/all");
            Assert.Equal(1170m, report.GetProperty("summary").GetProperty("netSales").GetDecimal());
            Assert.Equal(5, report.GetProperty("summary").GetProperty("invoiceCount").GetInt32());
        }
    }
    [Fact]
    public async Task Ambiguous_dates_wait_for_a_choice_and_publish_the_selected_local_day()
    {
        using var client = await Login(); var path = await StorePath(client);
        var bytes = Encoding.UTF8.GetBytes(StoreService.CsvHeader + "\nS1,1,03/04/2026,C1,P1,Ürün,1,10,0,paid,0\n");
        var response = await client.PostAsync(path + "/imports/inspect", Csv(bytes)); response.EnsureSuccessStatusCode();
        var inspection = (await response.Content.ReadFromJsonAsync<CsvInspection>())!;
        Assert.Null(inspection.Formats!.DateFormat); Assert.Equal(2, inspection.Formats.DateCandidates.Count);
        var d = new CsvMappingDefinition(1, inspection.Delimiter, "invariant", "dd/MM/yyyy", inspection.Headers, inspection.SuggestedColumns,
            new Dictionary<string, string> { ["paid"] = "paid" });
        var preview = await Body(await Preview(client, path, bytes, d)); await Confirm(client, path, preview);
        var report = await client.GetFromJsonAsync<JsonElement>(path + "/reports/all");
        Assert.Equal("2026-04-03", report.GetProperty("startDate").GetString());
        preview = await Body(await Preview(client, path, bytes, d with { DateFormat = "MM/dd/yyyy" })); await Confirm(client, path, preview);
        report = await client.GetFromJsonAsync<JsonElement>(path + "/reports/all");
        Assert.Equal("2026-03-04", report.GetProperty("startDate").GetString());
    }
    [Fact]
    public async Task Remembering_is_atomic_opt_in_deduplicated_and_does_not_block_sales_when_full()
    {
        using var client = await Login(); var path = await StorePath(client); var bytes = Fixture("MappingCanonical.csv"); var d = await Inspect(client, path, bytes);
        var preview = await Body(await Preview(client, path, bytes, d));
        Assert.Empty((await client.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!);
        var confirmPath = path + "/previews/" + preview.GetProperty("id").GetString() + "/confirm";
        await Body(await client.PostAsJsonAsync(confirmPath, new ConfirmImport(false)));
        Assert.Empty((await client.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!);
        preview = await Body(await Preview(client, path, bytes, d));
        confirmPath = path + "/previews/" + preview.GetProperty("id").GetString() + "/confirm";
        var learned = await Body(await client.PostAsJsonAsync(confirmPath, new { rememberMapping = true, definition = new { unit_price = "untrusted" } }));
        Assert.Equal("saved", learned.GetProperty("mappingMemory").GetString());
        var saved = (await client.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!;
        Assert.Single(saved); Assert.Equal("unit_price", saved[0].Definition.Columns["unit_price"]);
        preview = await Body(await Preview(client, path, bytes, d with { ExpectedHeaders = d.ExpectedHeaders.Reverse().ToArray() }));
        confirmPath = path + "/previews/" + preview.GetProperty("id").GetString() + "/confirm";
        learned = await Body(await client.PostAsJsonAsync(confirmPath, new ConfirmImport(true)));
        Assert.Equal("existing", learned.GetProperty("mappingMemory").GetString());
        Assert.Single((await client.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!);
        foreach (var n in Enumerable.Range(1, 9))
            await Body(await client.PostAsJsonAsync(path + "/mapping-profiles", new CreateCsvMappingProfile("Düzen " + n, d)), HttpStatusCode.Created);
        var changed = Encoding.UTF8.GetString(bytes).Replace("150.00", "160.00").TrimEnd().Split('\n').Select(row => row.TrimEnd('\r') + ",note");
        var newBytes = Encoding.UTF8.GetBytes(string.Join('\n', changed));
        var newDefinition = d with { ExpectedHeaders = d.ExpectedHeaders.Append("note").ToArray() };
        preview = await Body(await Preview(client, path, newBytes, newDefinition));
        var expected = preview.GetProperty("netSales").GetDecimal();
        confirmPath = path + "/previews/" + preview.GetProperty("id").GetString() + "/confirm";
        learned = await Body(await client.PostAsJsonAsync(confirmPath, new ConfirmImport(true)));
        Assert.Equal("full", learned.GetProperty("mappingMemory").GetString()); Assert.Equal(2, learned.GetProperty("version").GetInt64());
        Assert.Equal(10, (await client.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!.Length);
        var report = await client.GetFromJsonAsync<JsonElement>(path + "/reports/all");
        Assert.Equal(expected, report.GetProperty("summary").GetProperty("netSales").GetDecimal()); Assert.NotEqual(1170m, expected);
    }
    [Fact]
    public async Task Same_bytes_with_different_mapping_publish_the_changed_result()
    {
        using var client = await Login(); var path = await StorePath(client);
        var bytes = Encoding.UTF8.GetBytes(StoreService.CsvHeader + ",alternate_price\nS1,1,2026-01-10T14:30:00+03:00,C1,P1,Ürün,1,10.00,0.00,paid,0.00,20.00\n");
        var d = await Inspect(client, path, bytes);
        var first = await Body(await Preview(client, path, bytes, d)); await Confirm(client, path, first);
        var changed = d with { Columns = new Dictionary<string, string>(d.Columns) { ["unit_price"] = "alternate_price" } };
        var second = await Body(await Preview(client, path, bytes, changed)); Assert.Equal(20, second.GetProperty("netSales").GetDecimal());
        var result = await Confirm(client, path, second); Assert.Equal(2, result.GetProperty("version").GetInt64()); Assert.False(result.GetProperty("alreadyPublished").GetBoolean());
        var repeat = await Body(await Preview(client, path, bytes, changed)); var reused = await Confirm(client, path, repeat);
        Assert.Equal(2, reused.GetProperty("version").GetInt64()); Assert.True(reused.GetProperty("alreadyPublished").GetBoolean());
        var invalid = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("10.00", "-10.00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Preview(client, path, invalid, d)).StatusCode);
        var report = await client.GetFromJsonAsync<JsonElement>(path + "/reports/all"); Assert.Equal(20, report.GetProperty("summary").GetProperty("netSales").GetDecimal());
    }
    [Fact]
    public async Task Profiles_persist_are_store_local_and_cannot_be_read_or_deleted_by_another_owner()
    {
        using var owner = await Login(); using var other = await Login("b"); using var anonymous = Client();
        var path = await StorePath(owner); var otherPath = await StorePath(other); var bytes = Fixture("MappingCanonical.csv"); var d = await Inspect(owner, path, bytes);
        var profile = await Body(await owner.PostAsJsonAsync(path + "/mapping-profiles", new CreateCsvMappingProfile("Aylık dosya", d)), HttpStatusCode.Created);
        var id = profile.GetProperty("id").GetGuid();
        using var fresh = Client(); fresh.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
        var saved = await fresh.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"); Assert.Single(saved!); Assert.Equal(d.Columns, saved![0].Definition.Columns);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path + "/mapping-profiles", new CreateCsvMappingProfile("Aylık DOSYA", d))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path + "/mapping-profiles")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path + "/mapping-profiles")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(path + "/imports/inspect", Csv([0xff]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Preview(other, path, [0xff], d)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(path + "/mapping-profiles", new CreateCsvMappingProfile("Çapraz", d))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(path + "/mapping-profiles/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(otherPath + "/mapping-profiles/" + id)).StatusCode);
        var user = await owner.GetFromJsonAsync<JsonElement>("/api/account/me");
        await AssertProfileRls(id, user.GetProperty("id").GetString()!);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(path + "/mapping-profiles/" + id)).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!);
    }
    private async Task AssertProfileRls(Guid id, string owner)
    {
        await using var c = new NpgsqlConnection(_connection); await c.OpenAsync(); var role = "mapping_rls_" + _suffix;
        await using var setup = c.CreateCommand(); setup.CommandText = $"CREATE ROLE {role} NOLOGIN; GRANT USAGE ON SCHEMA commerce TO {role}; GRANT SELECT,INSERT,DELETE ON commerce.import_mapping_profiles TO {role}"; await setup.ExecuteNonQueryAsync();
        try
        {
            await using var tx = await c.BeginTransactionAsync(); await using var query = c.CreateCommand(); query.Transaction = tx;
            query.CommandText = $"SET LOCAL ROLE {role}; SELECT set_config('app.user_id','another-owner',true)"; await query.ExecuteNonQueryAsync();
            query.CommandText = "SELECT count(*) FROM commerce.import_mapping_profiles WHERE id=@id"; query.Parameters.AddWithValue("id", id);
            Assert.Equal(0L, await query.ExecuteScalarAsync()); query.Parameters.Clear();
            query.CommandText = "DELETE FROM commerce.import_mapping_profiles WHERE id=@id"; query.Parameters.AddWithValue("id", id); Assert.Equal(0, await query.ExecuteNonQueryAsync()); query.Parameters.Clear();
            query.CommandText = "SELECT set_config('app.user_id',@owner,true)"; query.Parameters.AddWithValue("owner", owner); await query.ExecuteNonQueryAsync(); query.Parameters.Clear();
            query.CommandText = "SELECT count(*) FROM commerce.import_mapping_profiles WHERE id=@id"; query.Parameters.AddWithValue("id", id); Assert.Equal(1L, await query.ExecuteScalarAsync());
            query.Parameters.Clear();
            query.CommandText = "INSERT INTO commerce.import_mapping_profiles(id,store_id,owner_id,name,settings) SELECT @newId,store_id,'another-owner','Sahte sahip',settings FROM commerce.import_mapping_profiles WHERE id=@id";
            query.Parameters.AddWithValue("newId", Guid.NewGuid()); query.Parameters.AddWithValue("id", id);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => query.ExecuteNonQueryAsync());
            Assert.Equal("42501", rejected.SqlState);
        }
        finally { setup.CommandText = $"DROP OWNED BY {role}; DROP ROLE {role}"; await setup.ExecuteNonQueryAsync(); }
    }
    [Fact]
    public async Task Concurrent_profile_creation_keeps_the_database_quota()
    {
        using var client = await Login(); var path = await StorePath(client); var d = await Inspect(client, path, Fixture("MappingCanonical.csv"));
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => client.PostAsJsonAsync(path + "/mapping-profiles", new CreateCsvMappingProfile("Profil " + i, d))));
        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created)); Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(10, (await client.GetFromJsonAsync<CsvMappingProfile[]>(path + "/mapping-profiles"))!.Length);
    }
    [Fact]
    public async Task Large_mapped_payload_is_allowed_but_limits_invalid_encoding_and_mapping_stay_enforced()
    {
        using var client = await Login(); var path = await StorePath(client);
        var bytes = Encoding.UTF8.GetBytes(StoreService.CsvHeader + ",note\n" + string.Join('\n', Enumerable.Range(1, 200).Select(i => $"S{i},1,2026-01-10T14:30:00+03:00,C1,P1,Ürün,1,10.00,0.00,paid,0.00," + new string('x', 150))));
        Assert.True(bytes.Length > 16384); var d = await Inspect(client, path, bytes);
        var valid = await Body(await Preview(client, path, bytes, d)); Assert.Equal(200, valid.GetProperty("paidOrders").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path + "/previews/mapped", new MappedCsvRequest("invalid!", d))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Preview(client, path, [0xff, 0xfe], d)).StatusCode);
        var oversize = new byte[StoreService.MaxBytes + 1]; Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Preview(client, path, oversize, d)).StatusCode);
        var invalid = d with { Columns = new Dictionary<string, string>(d.Columns) { ["owner_id"] = "sku" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await Preview(client, path, bytes, invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(path + "/mapping-profiles", new StringContent(JsonSerializer.Serialize(new { name = new string('x', 20000), definition = d }), Encoding.UTF8, "application/json"))).StatusCode);
        var store = await client.GetFromJsonAsync<JsonElement>(path); Assert.Equal(0, store.GetProperty("version").GetInt64());
    }
}
