# Changelog

## 1.0.0

Initial version of the E-Commerce Analytics Engine portfolio application.

### Added

- ASP.NET Core analytical endpoints for revenue/trends, product/category ranking,
  customer RFM, cohorts and materialized revenue summaries.
- Blazor Interactive Server Dashboard with four reference-data demonstration pages.
- PostgreSQL relational schema/constraints, versioned DbUp migrations and reference seed.
- Deterministic benchmark data generation, SQL plans/statistics and API measurements.
- Explicit summary freshness metadata, shared refresh runner and optional background worker.
- API health/readiness and the same guarded build/SQL/test preparation for local and CI use.
- Setup/demo/architecture/API/performance guides and real Dashboard screenshots.
- Isolated fresh-clone installation/HTTP check and retained verification evidence.

### Fixed

- Cohort breakpoint CSS so desktop uses the table while narrow layouts use cards.

### Scope

Measured medium data contains 100,000 orders and 300,070 items. Billion-row,
production SLA and commercial SaaS capabilities are not claimed.
Authentication, tenant isolation, store integrations and cloud production
deployment remain outside this release.

See [v1.0.0 notes](docs/releases/v1.0.0.md) for verification and known limitations.
Publication and the final tag target are verified in GitHub issue #50.
