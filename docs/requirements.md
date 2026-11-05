# E-Commerce Analytics Engine — v1 Requirements

Updated: 2026-11-05. Implemented baseline: main
`9f22a5bb42e87b09c671cc22b4fdceeec9f462d5`; documentation/demo finalization is #49.
This document defines the existing v1 behavior and its release boundaries.

## 1. Purpose

A backend-focused portfolio application for correct e-commerce analytics,
explicit PostgreSQL query control and measured optimization decisions.
A Blazor Interactive Server Dashboard presents the implemented API results.
The project demonstrates reproducible SQL/API experiments; it does not claim
validated billion-row throughput, commercial SaaS readiness or real-store data.

## 2. Technology and Structure

| Component | Technology |
| --- | --- |
| API and application | C#, ASP.NET Core, .NET 10 |
| Dashboard | Blazor Web App, Interactive Server |
| Database | PostgreSQL 18, local Docker Compose |
| Data access | Dapper and Npgsql; shared connection pool |
| Migrations | Separate DbUp console runner; embedded SQL |
| Verification | xUnit unit/integration tests and transactional SQL checks |
| CI | GitHub Actions on Ubuntu; same PowerShell pipeline as local |
| Analysis tools | EXPLAIN (ANALYZE, BUFFERS), pg_stat_statements, API benchmark CLI |

## 3. Analytical Rules

- Include completed orders in sales analytics; exclude pending/cancelled orders.
- Use historical order-item prices and discounts, not the product's current price.
- Item revenue is quantity multiplied by unit price, minus the whole-line discount.
- Use Europe/Istanbul for reporting calendar boundaries; exclusive end dates.
- Support TRY in v1; currency conversion is outside scope.
- Count distinct orders/customers at their intended aggregation level.
- Preserve inactive products' valid historical sales and zero-revenue sales.
- Apply deterministic tie ordering and explicit row limits where defined.
- Do not restrict real application queries to the REF fixture-code prefix.

## 4. Functional Requirements

| ID | Implemented capability | Contract / boundary |
| --- | --- | --- |
| FR-01 | Daily/monthly live revenue | Date range and interval; zero-filled periods; revenue/order count |
| FR-02 | Product ranking | Revenue/quantity metric, limit, optional category code; shared ranks with stable exact row limit |
| FR-03 | Category performance | Category revenue/quantity and ranking; filter/limit semantics defined by contract |
| FR-04 | Customer RFM | Analysis date, optional observation start and limit; raw metrics plus fixed-v1 scores/code/segment |
| FR-05 | Monthly cohorts | First completed purchase across prior history; month-aligned cohort/observation bounds; retention and explicit unobserved periods |
| FR-06 | Revenue trends | Daily zero-filled series, cumulative revenue and configurable moving-average window |
| FR-07 | Materialized revenue summary | Same date/interval revenue contract plus data source, snapshot version/timestamps/age/staleness; 503 when uninitialized |
| FR-08 | Summary refresh | Shared transactional refresher, explicit CLI and optional scheduled worker; metadata and view remain consistent |
| FR-09 | Dashboard | Overview, products/categories, customer RFM and cohorts; filters, loading/empty/error states and responsive navigation |
| FR-10 | Health/readiness | Liveness independent of DB; readiness checks PostgreSQL with bounded timeout; minimal safe JSON |
| FR-11 | Category-local Top-N SQL | Independently verified prepared SQL; exact N per category with deterministic positions; no separate HTTP/UI surface |

Revenue/product/trend requests have bounded date ranges as specified by their
parsers. RFM permits longer observation ranges; do not apply the 366-day rule
universally. Cohort uses month boundaries and its own 24-calendar-month bound.
API details remain in [docs/api](api/), including invalid/duplicate parameters,
exclusive bounds, safe error responses and cancellation behavior.

The Dashboard calls the REST API from its server; it has no direct database
access. Its Overview uses live revenue and trend endpoints, not automatic
materialized fallback. The summary worker is disabled by default and suppressed
in the Testing environment. Stale materialized results remain explicitly marked
in successful responses; a stale snapshot is distinct from an uninitialized one.

## 5. Non-Functional Requirements

### NFR-01: Correctness and Reliability

Known reference fixtures verify business rules, SQL and HTTP behavior. Constraints
protect the relational model. Existing automated suites run through the same
local/CI command. Integration collections execute serially within the test
assembly because mutable summary state/fixtures share one test database.

The verified baseline passed 55 unit and 221 integration cases with zero failures
or skips on Windows and Ubuntu. These are dated evidence counts, not permanent
acceptance totals for future suites. Logs/TRX and source hashes are retained.

### NFR-02: Repeatable Performance Measurement

Measurements include SQL execution/planning, buffers and storage; API latency
percentiles/throughput; and refresh cost separately from materialized read cost.
Record dataset, source commit, configuration and repeated observations. Report
regressions and inconclusive experiments as well as improvements.

Executed generator profiles include small (10,000 orders) and medium (100,000
orders). Recorded medium data contains 300,070 order items. A seeded generator
supports repeatable data preparation; actual records and verification output
identify each experiment. No hardware-independent latency target or billion-row
capability is asserted.

### NFR-03: Maintainability

Keep API, Application, Domain and Infrastructure responsibilities distinct.
Dashboard and Migrations are separate entry points. Application does not depend
on Infrastructure; DI in the API selects implementations. Update applied schema
through new versioned migrations, rather than editing executed scripts.

### NFR-04: Configuration and Security

- Keep credentials outside Git; `.env.example` contains only sample values.
- Parameterize application query inputs and validate API requests.
- Return safe errors without SQL, connection strings or stack traces.
- Limit local Compose exposure to loopback.
- Keep production deployment, user authentication and authorization outside v1.
- A local demo is not an authenticated multi-user service.

### NFR-05: Reproducibility and Operations

Use `global.json` with SDK 10.0.402 and latestPatch within the same feature band.
Record the selected SDK/runtime/server versions rather than assuming identical
patches. Test preparation provisions only ecommerce_analytics_tests if absent,
applies migrations, loads reference data, initializes summary state and runs SQL
and .NET checks. It does not silently reset unknown data or touch benchmark data.

GitHub Actions has read-only repository token permissions, uses disposable
PostgreSQL, uploads evidence and performs cleanup. Developer connection settings
are restored by the test pipeline. Manual local connection configuration changes
only the current terminal and does not store credentials in files.

## 6. Data and Optimization Scope

The analytics schema contains customers, categories, products, orders and order
items, plus the daily revenue materialized view and refresh metadata. See the
[data model](database/data-model.md) and [reference dataset](database/reference-dataset.md).

Production-schema changes through the baseline are migrations 0001–0004.
The completed-order date index and summary storage were promoted through
migrations. Partitioning was evaluated in isolated benchmark copies and not
promoted: the measured sample did not show a stable gain. Raising global
work_mem was likewise not adopted. See the [final performance report](performance/final-performance-report.md).

## 7. In Scope and Exclusions

In scope: the analytical REST API, existing Blazor Dashboard, advanced SQL,
deterministic reference/benchmark data, bounded optimization experiments,
health/readiness, existing tests/CI, setup documentation and an honest local demo.

Outside v1: tenant isolation and commercial SaaS, store integrations/imports,
payment processing, real customer transactions, authentication/authorization,
distributed data processing, public-cloud production deployment, trained RFM
prediction models and additional product features.

## 8. v1 Release Acceptance

- Existing analytical behavior and Dashboard match documented contracts.
- Setup, migrations/reference data and test preparation are repeatable.
- Local and hosted CI are green for reviewed sources; evidence is identifiable.
- Performance claims state measured dataset, conditions and limitations.
- README/setup/demo documentation includes actual Dashboard screenshots.
- A bounded clean-install check, known limitations and v1.0.0 tag/release notes
  complete the final release package. They are not claimed complete by this draft.
