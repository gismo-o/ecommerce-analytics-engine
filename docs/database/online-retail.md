# UCI Online Retail Integration

Issue #51 extends the completed v1 portfolio backend with a real historical
dataset and a React Native/Expo client. The TRY reference and benchmark data stay
in `analytics`; the GBP dataset lives in the new `retail` schema (migration 0005).

## Source

Chen, D. (2015). Online Retail [Dataset]. UCI Machine Learning Repository.
DOI https://doi.org/10.24432/C5BW33
https://archive.ics.uci.edu/dataset/352/online+retail
License: CC BY 4.0, https://creativecommons.org/licenses/by/4.0/

Original `Online Retail.xlsx`: 23,715,344 bytes.
SHA-256: `43465a06f2ccf7c8b5bd2892bc7defb52f97487934fe93b16ae4c3936424676d`.
The importer accepts this exact source. It is not an arbitrary Excel upload parser.
The original workbook contains InvoiceNo, StockCode, Description, Quantity,
InvoiceDate, UnitPrice, CustomerID and Country.

Observed source: 541,909 rows, 135,080 missing customer IDs, 1,454 missing
descriptions, 5,268 exact duplicate rows. These are workbook observations;
the source webpage's blanket “no missing values” label is not used as a data-quality guarantee.

## Classification and Money

Order of classification is significant:

1. Repeated tuples of all eight source values after numeric unit-price normalization: `duplicate`.
2. UnitPrice <= 0, Quantity = 0 or blank Description: `non_revenue`.
3. POST, DOT, C2, D, M, S, BANK CHARGES, AMAZONFEE, CRUK, B and gift_ prefixed
   codes (case-insensitive): `non_merchandise`.
4. Six-digit invoice with positive quantity: `sale`.
5. C-prefixed six-digit invoice with negative quantity: `credit`.
6. Remaining sign/invoice combinations: `adjustment`.

All source rows are retained with their source row number. UnitPrice is normalized
to four decimal places, removing Excel binary floating representation noise.
Line amounts are rounded to GBP pence, midpoint away from zero, before aggregation.
Identical rows remain in the raw table and are counted once in eligible metrics.
This deduplication choice is explicit; the source does not give a separate line ID.

| Classification | Source rows |
| --- | ---: |
| sale | 522540 |
| credit | 8668 |
| duplicate | 5268 |
| non_merchandise | 2921 |
| non_revenue | 2512 |
| adjustment | 0 |

Eligible merchandise lines: 531,208. Gross = positive merchandise sales;
credit amount = absolute value of eligible negative credit lines; net = gross - credits.
Shipping, fees, voucher/manual financial entries are excluded from these product
sales measures. Net sales are not profit. C-prefixed records establish a negative
credit/cancellation entry, not physical return delivery or fulfilment status.

Anonymous sales contribute to revenue and invoices; RFM/cohort require a customer ID.
There are no source categories, costs or product photos; these are not fabricated.

## Dates, Customers and Cohorts

Coverage: 2010-12-01 08:26 through 2011-12-09 12:50, as recorded.
The source does not document a timezone; values remain timestamp without time zone.
No İstanbul/UTC conversion is asserted. Period ends are exclusive.
The December 2011 report ends at 2011-12-10 and is explicitly partial.

RFM is calculated within the selected reporting period. Recency is relative to
the report's exclusive end date, frequency counts distinct positive purchase
invoices, and monetary is eligible net sales for that customer in the period.
These fixed rule groups are descriptive, not a trained model:

- `at_risk`: recency > 90 days.
- `loyal`: otherwise frequency >= 3 and recency <= 60.
- `new`: otherwise frequency = 1 and recency <= 30.
- `active`: otherwise.

Customer lists expose only the top 100 by period net sales; segment counts use
the whole eligible customer population. A customer with multiple source countries
is labelled accordingly. Cohort starts with each known customer's first eligible
purchase in all source history before the report end; cohorts shown start within
the report range. Retention counts customers with positive purchases. Six month
offsets are shown; unobserved future cells remain null rather than zero.

## Import and Read Model

The .NET CLI streams the original XLSX, bulk copies raw rows through Npgsql, then
generates all-history plus 13 monthly PostgreSQL JSON reports in the same transaction.
An advisory transaction lock serializes imports; matching source is skipped on
repeat. Failure/cancellation rolls back the transaction. No automatic reset/drop
is used. The CLI requires its database argument to match the AnalyticsDb connection.

The API reads committed snapshots:

- `GET /api/retail/manifest`: source, license, quality and available periods; 503 before import.
- `GET /api/retail/reports/all`: whole historical period.
- `GET /api/retail/reports/yyyy-MM`: available month; malformed period 400, unavailable period 404.

The mobile bundle contains exported reports from the same PostgreSQL builder,
with source attribution and quality metadata. This provides a labelled historical
offline mode. API mode is explicit and never silently substitutes bundle data.
These public historical endpoints use no credentials. Existing analytics endpoints
continue to use their original TRY contracts.

## Observed Checks

On PostgreSQL 18.6 / .NET SDK 10.0.402, original-file import, repeat import,
identical re-export and seven API/health status checks passed. Fourteen report
summaries were independently reconciled against pandas + decimal source calculations.
All-source totals under the above rules: gross GBP 10,247,219.32; credits
GBP 475,901.16; net GBP 9,771,318.16; 19,773 positive purchase invoices;
4,334 known purchasing customers.

Source and reconciliation records: `docs/verification/public-retail/`.
Mobile setup, source license and device limitations:
`mobile/ECommerceAnalytics.Mobile/README.md`.
