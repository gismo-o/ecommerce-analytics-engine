using ECommerceAnalytics.Application.Stores.Finance;
using System.Globalization;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

internal sealed record ShopifyOrderReadResult(IReadOnlyList<SalesLine> Lines, int RefundedUnits);

public sealed class ShopifyOrderReader(ShopifyConnectionFlow access, IShopifyOrdersGateway gateway, IShopifyGateway identity) : IShopifyOrderReader
{
    private const int MaxOrders = 500;
    private const string Money = "shopMoney { amount currencyCode }";
    private const string LineFields = "id name variant { id } quantity originalUnitPriceSet { " + Money + " } discountAllocations { allocatedAmountSet { " + Money + " } } taxLines(first: 9) { priceSet { " + Money + " } }";
    private const string Lines = "nodes { " + LineFields + " } pageInfo { hasNextPage endCursor }";
    internal const string OrdersQuery = """
        query ImportOrders($filter: String!, $after: String) {
          orders(first: 2, after: $after, sortKey: CREATED_AT, query: $filter) {
            pageInfo { hasNextPage endCursor }
            nodes { id createdAt updatedAt edited test taxesIncluded estimatedTaxes dutiesIncluded displayFinancialStatus cancelledAt
              customer { id } subtotalPriceSet { shopMoney { amount currencyCode } }
              currentSubtotalPriceSet { shopMoney { amount currencyCode } }
              totalRefundedSet { shopMoney { amount currencyCode } }
              refunds(first: 21) { id }
              lineItems(first: 10) { LINE_FIELDS }
            }
          }
        }
        """;
    private const string RefundQuery = """
        query ImportRefund($id: ID!) {
          refund(id: $id) { id order { id } totalRefundedSet { shopMoney { amount currencyCode } }
            refundLineItems(first: 101) {
              pageInfo { hasNextPage }
              nodes { id quantity lineItem { id } subtotalSet { shopMoney { amount currencyCode } } totalTaxSet { shopMoney { amount currencyCode } } }
            }
            refundShippingLines(first: 21) {
              pageInfo { hasNextPage }
              nodes { id subtotalAmountSet { shopMoney { amount currencyCode } } taxAmountSet { shopMoney { amount currencyCode } } }
            }
            transactions(first: 21) {
              pageInfo { hasNextPage }
              nodes { id kind status amountSet { shopMoney { amount currencyCode } } }
            }
          }
        }
        """;
    private const string MoreLinesQuery = "query ImportOrderLines($id: ID!, $after: String!) { order(id: $id) { id updatedAt lineItems(first: 10, after: $after) { " + Lines + " } } }";
    private const string VersionsQuery = "query ImportOrderVersions($ids: [ID!]!) { nodes(ids: $ids) { ... on Order { id updatedAt } } }";
    public async Task<IReadOnlyList<SalesLine>> ReadAsync(string owner, Guid store, ShopifyFetchSpec spec, CancellationToken ct)
        => (await ReadOrdersAsync(owner, store, spec, false, ct)).Lines;

    internal Task<ShopifyOrderReadResult> ReadTestOrdersAsync(string owner, Guid store, ShopifyFetchSpec spec, CancellationToken ct)
        => ReadOrdersAsync(owner, store, spec, true, ct);

    private async Task<ShopifyOrderReadResult> ReadOrdersAsync(string owner, Guid store, ShopifyFetchSpec spec, bool testOrders, CancellationToken ct)
    {
        if (spec.Source.Kind != "shopify" || spec.Source.WindowEnd <= spec.Source.WindowStart || spec.Source.WindowEnd - spec.Source.WindowStart > TimeSpan.FromDays(testOrders ? 30 : 60)) throw Invalid();
        var shop = await access.ReadAuthorizedAsync(owner, store, spec.Binding, (domain, token, tokenCt) => identity.ReadShopAsync(domain, token, tokenCt), ct);
        if (shop.Id != spec.Binding.RemoteShopId || shop.Domain != spec.Binding.ShopDomain) throw ShopifySecurity.Reconnect();
        if (shop.Currency != spec.Currency || shop.TimeZone != spec.TimeZone) throw Error("shopify_currency");
        async Task<JsonDocument> Query(string query, object variables) =>
            await access.ReadAuthorizedAsync(owner, store, spec.Binding, (domain, token, tokenCt) => gateway.QueryAsync(domain, token, query, variables, tokenCt), ct);
        var refundedUnits = 0;
        var output = new List<SalesLine>(); var versions = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var cursors = new HashSet<string>(StringComparer.Ordinal); string? after = null;
        var filter = $"created_at:>='{spec.Source.WindowStart.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffffffZ}' created_at:<'{spec.Source.WindowEnd.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffffffZ}' test:{(testOrders ? "true" : "false")}";
        var selectedLines = testOrders ? Lines.Replace("variant { id }", "", StringComparison.Ordinal) : Lines;
        var orderQuery = OrdersQuery.Replace("LINE_FIELDS", selectedLines, StringComparison.Ordinal);
        var moreLinesQuery = MoreLinesQuery.Replace(Lines, selectedLines, StringComparison.Ordinal);
        if (testOrders) orderQuery = orderQuery.Replace("customer { id }", "", StringComparison.Ordinal);
        try
        {
            do
            {
                using var page = await Query(orderQuery, new { filter, after });
                var connection = page.RootElement.GetProperty("data").GetProperty("orders");
                var orders = Nodes(connection, 2);
                foreach (var order in orders)
                {
                    var id = Id(order, "Order"); var updated = Timestamp(order, "updatedAt");
                    if (!versions.TryAdd(id, updated)) throw Invalid();
                    if (versions.Count > MaxOrders) throw Error("shopify_limit");
                    var created = Timestamp(order, "createdAt");
                    if (created < spec.Source.WindowStart || created >= spec.Source.WindowEnd || order.GetProperty("test").GetBoolean() != testOrders) throw Invalid();
                    var taxesIncluded = order.GetProperty("taxesIncluded").GetBoolean();
                    if (order.GetProperty("estimatedTaxes").GetBoolean() || order.GetProperty("dutiesIncluded").GetBoolean()) throw Error("shopify_financials");
                    if (order.GetProperty("edited").GetBoolean()) throw Error("shopify_unsupported");
                    var financial = order.GetProperty("displayFinancialStatus").GetString();
                    var state = financial switch
                    {
                        "PAID" or "PARTIALLY_REFUNDED" or "REFUNDED" => "paid",
                        "PENDING" or "AUTHORIZED" => "pending",
                        "VOIDED" or "EXPIRED" => "cancelled",
                        _ => throw Error("shopify_unsupported")
                    };
                    if (state != "paid" && order.GetProperty("cancelledAt").ValueKind != JsonValueKind.Null) state = "cancelled";
                    string? customer = testOrders || order.GetProperty("customer").ValueKind == JsonValueKind.Null ? null : Id(order.GetProperty("customer"), "Customer");
                    var rawLines = new Dictionary<string, SalesLine>(StringComparer.Ordinal);
                    var lineConnection = order.GetProperty("lineItems"); var lineCursors = new HashSet<string>(StringComparer.Ordinal);
                    while (true)
                    {
                        foreach (var line in Nodes(lineConnection, 10))
                        {
                            var lineId = Id(line, "LineItem");
                            var quantity = line.GetProperty("quantity").GetInt32();
                            var price = Amount(line.GetProperty("originalUnitPriceSet"), spec.Currency);
                            var allocations = line.GetProperty("discountAllocations");
                            if (allocations.ValueKind != JsonValueKind.Array || allocations.GetArrayLength() > 100) throw Invalid();
                            var discount = allocations.EnumerateArray().Sum(x => Amount(x.GetProperty("allocatedAmountSet"), spec.Currency));
                            // SKU aynı olabilir; ürünleri kalıcı çeşit kimliğiyle ayır.
                            var sku = lineId;
                            if (!testOrders)
                            {
                                var variant = line.GetProperty("variant");
                                if (variant.ValueKind != JsonValueKind.Null) sku = Id(variant, "ProductVariant");
                            }
                            var taxLines = line.GetProperty("taxLines");
                            if (taxLines.ValueKind != JsonValueKind.Array || taxLines.GetArrayLength() > 8) throw Error("shopify_limit");
                            var tax = taxLines.EnumerateArray().Sum(x => Amount(x.GetProperty("priceSet"), spec.Currency));
                            var normalized = new SalesLine(id, rawLines.Count + 1, created, customer, sku,
                                line.GetProperty("name").GetString()!, quantity, price, discount, state, 0, new(tax, 0, taxesIncluded));
                            if (!rawLines.TryAdd(lineId, normalized)) throw Invalid();
                            if (rawLines.Count + output.Count > StoreService.MaxRows) throw Error("shopify_limit");
                        }
                        var cursor = Next(lineConnection, lineCursors);
                        if (cursor is null) break;
                        using var more = await Query(moreLinesQuery, new { id, after = cursor });
                        var nextOrder = more.RootElement.GetProperty("data").GetProperty("order");
                        if (Id(nextOrder, "Order") != id || Timestamp(nextOrder, "updatedAt") != updated) throw Invalid();
                        lineConnection = nextOrder.GetProperty("lineItems").Clone();
                    }
                    if (rawLines.Count == 0) throw Invalid();
                    var refunds = order.GetProperty("refunds");
                    if (refunds.ValueKind != JsonValueKind.Array || refunds.GetArrayLength() > 20) throw Error("shopify_limit");
                    var seenRefunds = new HashSet<string>(StringComparer.Ordinal); var productRefunds = new List<SettledProductRefund>(); decimal settled = 0;
                    foreach (var reference in refunds.EnumerateArray())
                    {
                        var refundId = Id(reference, "Refund"); if (!seenRefunds.Add(refundId)) throw Invalid();
                        using var document = await Query(RefundQuery, new { id = refundId });
                        var refund = document.RootElement.GetProperty("data").GetProperty("refund");
                        if (Id(refund, "Refund") != refundId || Id(refund.GetProperty("order"), "Order") != id) throw Invalid();
                        var refundLines = CompleteNodes(refund.GetProperty("refundLineItems"), 100);
                        var transactions = CompleteNodes(refund.GetProperty("transactions"), 20);
                        var transactionIds = new HashSet<string>(StringComparer.Ordinal); decimal transferred = 0;
                        foreach (var transaction in transactions)
                        {
                            if (!transactionIds.Add(Id(transaction, "OrderTransaction"))) throw Invalid();
                            if (transaction.GetProperty("kind").GetString() != "REFUND" || transaction.GetProperty("status").GetString() != "SUCCESS") throw Error("shopify_unsupported");
                            transferred += Amount(transaction.GetProperty("amountSet"), spec.Currency);
                        }
                        var refundTotal = Amount(refund.GetProperty("totalRefundedSet"), spec.Currency);
                        if (transactions.Length == 0 || transferred != refundTotal) throw Error("shopify_unsupported");
                        var allocations = new List<ProductRefundLine>(); var refundLineIds = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var item in refundLines)
                        {
                            if (!refundLineIds.Add(Id(item, "RefundLineItem"))) throw Invalid();
                            var lineId = Id(item.GetProperty("lineItem"), "LineItem");
                            if (!rawLines.ContainsKey(lineId)) throw Invalid();
                            allocations.Add(new(lineId, item.GetProperty("quantity").GetInt32(),
                                Amount(item.GetProperty("subtotalSet"), spec.Currency), Amount(item.GetProperty("totalTaxSet"), spec.Currency)));
                        }
                        var shipping = RefundedShipping(refund, spec.Currency, taxesIncluded);
                        var productPayment = transferred - shipping;
                        if (productPayment < 0 || (allocations.Count == 0 && productPayment != 0)) throw Error("shopify_financials");
                        if (allocations.Count > 0) productRefunds.Add(new(productPayment, allocations));
                        settled += transferred;
                    }
                    if (settled != Amount(order.GetProperty("totalRefundedSet"), spec.Currency)) throw Error("shopify_unsupported");
                    if (settled > 0 && financial is not ("PARTIALLY_REFUNDED" or "REFUNDED")) throw Error("shopify_unsupported");
                    var reconciled = SalesFinancialRules.ReconcileOrder(rawLines,
                        Amount(order.GetProperty("subtotalPriceSet"), spec.Currency), Amount(order.GetProperty("currentSubtotalPriceSet"), spec.Currency), taxesIncluded, productRefunds);
                    if (testOrders) refundedUnits = checked(refundedUnits + productRefunds.Sum(refund => refund.Lines.Sum(line => line.Quantity)));
                    output.AddRange(reconciled.OrderBy(x => x.Key, StringComparer.Ordinal).Select((x, index) => x.Value with { LineNumber = index + 1 }));
                }
                after = Next(connection, cursors);
                if (after is not null && orders.Length == 0) throw Invalid();
            } while (after is not null);
            // Ayrı isteklerde değişen siparişi tek bir tutarlı kayıt gibi yayımlama.
            foreach (var ids in versions.Keys.Chunk(50))
            {
                using var check = await Query(VersionsQuery, new { ids });
                var nodes = check.RootElement.GetProperty("data").GetProperty("nodes");
                if (nodes.ValueKind != JsonValueKind.Array || nodes.GetArrayLength() != ids.Length) throw Invalid();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var node in nodes.EnumerateArray())
                {
                    var id = Id(node, "Order");
                    if (!ids.Contains(id, StringComparer.Ordinal) || !seen.Add(id) || Timestamp(node, "updatedAt") != versions[id]) throw Invalid();
                }
            }
            Validate(output);
            return new ShopifyOrderReadResult(output, refundedUnits);
        }
        catch (SalesFinancialException) { throw Error("shopify_financials"); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw Invalid(); }
    }
    private static decimal RefundedShipping(JsonElement refund, string currency, bool taxesIncluded)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        decimal total = 0;
        foreach (var line in CompleteNodes(refund.GetProperty("refundShippingLines"), 20))
        {
            if (!ids.Add(Id(line, "RefundShippingLine"))) throw Invalid();
            var subtotal = Amount(line.GetProperty("subtotalAmountSet"), currency);
            var tax = Amount(line.GetProperty("taxAmountSet"), currency);
            // Vergi dahil kargoda alt toplamın vergi esasını tahmin etme.
            if (taxesIncluded && tax > 0) throw Error("shopify_unsupported");
            total += subtotal + tax;
        }
        return total;
    }
    private static void Validate(List<SalesLine> lines)
    {
        if (lines.Count == 0) return;
        var culture = CultureInfo.InvariantCulture;
        var validated = CanonicalSalesValidator.Validate(lines.Select(x => new[] { x.OrderNumber, x.LineNumber.ToString(culture), x.OrderedAt.ToString("O", culture), x.CustomerCode ?? "", x.Sku, x.ProductName,
            x.Quantity.ToString(culture), x.UnitPrice.ToString("0.00", culture), x.DiscountAmount.ToString("0.00", culture), x.Status, x.RefundAmount.ToString("0.00", culture) }));
        if (validated.ErrorCount > 0 || SalesImportRules.ValidateTotals(validated).ErrorCount > 0) throw Error("shopify_unsupported");
    }
    private static JsonElement[] Nodes(JsonElement connection, int max)
    {
        var nodes = connection.GetProperty("nodes");
        if (nodes.ValueKind != JsonValueKind.Array || nodes.GetArrayLength() > max) throw Invalid();
        return nodes.EnumerateArray().ToArray();
    }
    private static JsonElement[] CompleteNodes(JsonElement connection, int max)
    {
        if (connection.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean()) throw Error("shopify_limit");
        return Nodes(connection, max);
    }
    private static string? Next(JsonElement connection, HashSet<string> cursors)
    {
        if (!connection.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean()) return null;
        var cursor = connection.GetProperty("pageInfo").GetProperty("endCursor").GetString();
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 2048 || !cursors.Add(cursor)) throw Invalid();
        return cursor;
    }
    private static DateTimeOffset Timestamp(JsonElement element, string name) =>
        CanonicalSalesValidator.TryTimestamp(element.GetProperty(name).GetString()!, out var time) ? time : throw Invalid();
    private static string Id(JsonElement element, string kind)
    {
        var id = element.GetProperty("id").GetString(); var prefix = "gid://shopify/" + kind + "/";
        if (id is null || !id.StartsWith(prefix, StringComparison.Ordinal) || id.Length <= prefix.Length || id.Length > prefix.Length + 20 || id[prefix.Length] == '0' || id[prefix.Length..].Any(c => !char.IsAsciiDigit(c))) throw Invalid();
        return id;
    }
    private static decimal Amount(JsonElement bag, string currency)
    {
        var money = bag.GetProperty("shopMoney");
        if (money.GetProperty("currencyCode").GetString() != currency) throw Error("shopify_currency");
        var value = money.GetProperty("amount").GetString();
        if (value is null || value.Length > 24 || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount < 0 || amount > 1_000_000_000_000m || decimal.Round(amount, 2) != amount) throw Error("shopify_unsupported");
        return decimal.Round(amount, 2);
    }
    private static StoreFlowException Error(string code) => new(422, code, Application.Stores.Jobs.ImportJobPolicy.Message(code)!);
    private static StoreFlowException Invalid() => Error("shopify_response");
}

