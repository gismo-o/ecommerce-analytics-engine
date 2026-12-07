using ECommerceAnalytics.Application.Stores.Finance;
using System.Globalization;

namespace ECommerceAnalytics.Application.Stores;

public static class StoreReportBuilder
{
    // Finansal kurallar HTTP, SQL ve arayüzden bağımsızdır. Shopify geçmişi kopyalardan ayrı okunur.
    public static object Build(Store store, IReadOnlyList<SalesLine> lines, string period, ImportSource? source = null)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(store.TimeZone);
        DateOnly Day(SalesLine l) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(l.OrderedAt, zone).DateTime);
        var partial = source?.Kind is "shopify" or "trendyol" or "woocommerce" or "ikas" or "hepsiburada" or "etsy";
        var first = partial ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(source!.HistoryStart ?? source.WindowStart, zone).DateTime) : lines.Min(Day);
        var last = lines.Max(Day).AddDays(1);
        DateOnly? observedEndDay = null;
        if (partial)
        {
            var observedEnd = TimeZoneInfo.ConvertTime(source!.WindowEnd, zone);
            observedEndDay = DateOnly.FromDateTime(observedEnd.DateTime);
            last = observedEnd.TimeOfDay == TimeSpan.Zero ? observedEndDay.Value : observedEndDay.Value.AddDays(1);
        }
        var periods = lines.Select(x => Day(x).ToString("yyyy-MM", CultureInfo.InvariantCulture)).Distinct().OrderDescending().ToArray();
        var start = first;
        var end = last;
        if (period != "all")
        {
            if (!DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
                throw new StoreFlowException(400, "invalid_period", "Dönem all veya YYYY-MM olmalıdır.");
            if (!periods.Contains(period)) throw new StoreFlowException(404, "period_missing", "Bu dönemde kayıt yok.");
            end = start.AddMonths(1);
            if (end > last) end = last;
            if (partial && start < first) start = first;
        }
        var paidHistory = lines.Where(x => x.Status == "paid").ToArray();
        var selected = paidHistory.Where(x => Day(x) >= start && Day(x) < end).ToArray();
        decimal Gross(IEnumerable<SalesLine> x) => x.Sum(l => l.Gross);
        decimal Net(IEnumerable<SalesLine> x) => x.Sum(l => l.Gross - l.RefundAmount);
        var gross = Gross(selected);
        var refunds = selected.Sum(x => x.RefundAmount);
        var anonymousLines = selected.Where(line => line.CustomerCode is null).ToArray();
        var invoices = selected.Select(x => x.OrderNumber).Distinct().Count();
        var customers = selected.Where(x => x.CustomerCode is not null).GroupBy(x => x.CustomerCode!)
            .Select(g =>
            {
                var asOf = observedEndDay is not null && observedEndDay < end ? observedEndDay.Value : end;
                var recency = asOf.DayNumber - g.Max(Day).DayNumber;
                var frequency = g.Select(x => x.OrderNumber).Distinct().Count();
                return new { id = g.Key, country = "", recencyDays = recency, frequency, netSales = Net(g),
                    segment = partial ? "active" : recency > 90 ? "at_risk" : frequency >= 3 && recency <= 60 ? "loyal" : frequency == 1 && recency <= 30 ? "new" : "active" };
            }).ToArray();
        var rankedCustomers = customers.OrderByDescending(customer => customer.netSales)
            .ThenBy(customer => customer.id, StringComparer.Ordinal).ToArray();
        var days = selected.GroupBy(Day).ToDictionary(g => g.Key, g => new { net = Net(g), gross = Gross(g) });
        var daily = Enumerable.Range(0, end.DayNumber - start.DayNumber).Select(i => start.AddDays(i))
            .Select(d => new { date = d, netSales = days.GetValueOrDefault(d)?.net ?? 0, grossSales = days.GetValueOrDefault(d)?.gross ?? 0 }).ToArray();
        var monthStart = new DateOnly(start.Year, start.Month, 1);
        var allCustomers = paidHistory.Where(x => x.CustomerCode != null).GroupBy(x => x.CustomerCode!)
            .Select(g => new { id = g.Key, first = g.Min(Day), months = g.Select(x => new DateOnly(Day(x).Year, Day(x).Month, 1)).Distinct().ToArray() }).ToArray();
        var cohorts = allCustomers.Where(c => c.first >= monthStart && c.first < end)
            .GroupBy(c => new DateOnly(c.first.Year, c.first.Month, 1)).OrderByDescending(g => g.Key).Take(6).Reverse()
            .Select(g => new { month = g.Key.ToString("yyyy-MM"), size = g.Count(), cells = Enumerable.Range(0, 6).Select(offset =>
            {
                var month = g.Key.AddMonths(offset);
                if (month >= end) return null;
                var active = g.Count(c => c.months.Contains(month));
                return new { active, rate = Math.Round(100m * active / g.Count(), 2) };
            }).ToArray() }).ToArray();
        var products = selected.GroupBy(x => x.Sku).Select(g => new { sku = g.Key,
                name = g.OrderByDescending(x => x.OrderedAt).ThenBy(x => x.OrderNumber, StringComparer.Ordinal).First().ProductName,
                netSales = Net(g), unitsSold = g.Sum(x => (long)x.Quantity), creditedUnits = (long?)null }).ToArray();
        return new
        {
            source, period, startDate = start, endDate = end, store.Currency, rulesVersion = "store-csv-v1",
            dateBasis = store.TimeZone, storeId = store.Id, snapshotVersion = store.Version, publishedAt = store.PublishedAt,
            periods = new[] { "all" }.Concat(periods),
            summary = new { taxes = SalesFinancialRules.SummarizeTaxes(lines, selected), grossSales = gross, credits = refunds, netSales = gross - refunds,
                invoiceCount = invoices, customerCount = customers.Length, unitsSold = selected.Sum(x => (long)x.Quantity),
                averageInvoice = invoices == 0 ? 0 : Math.Round(gross / invoices, 2),
                creditRate = gross == 0 ? 0 : Math.Round(refunds * 100 / gross, 2), anonymousSaleLines = anonymousLines.Length,
                anonymousSales = new { orderCount = anonymousLines.Select(line => line.OrderNumber).Distinct().Count(), netSales = Net(anonymousLines) } },
            daily,
            products = products.OrderByDescending(product => product.netSales).ThenBy(product => product.sku, StringComparer.Ordinal).Take(100),
            productsByUnits = products.Length > 100
                ? products.OrderByDescending(product => product.unitsSold).ThenBy(product => product.sku, StringComparer.Ordinal).Take(100).ToArray()
                : null,
            customers = rankedCustomers.Take(100),
            segments = rankedCustomers.GroupBy(customer => customer.segment).Select(group => new
            {
                key = group.Key, count = group.Count(),
                customers = !partial && rankedCustomers.Length > 100 ? group.Take(100).ToArray() : null
            }),
            countries = Array.Empty<object>(), cohorts = partial ? [] : cohorts
        };
    }
}

