# Reproducible Tests and CI

Issue: #48. Milestone: M13 — Operational Readiness.

The local command and GitHub Actions run the same pipeline. It builds the
solution, prepares the dedicated test database, runs the existing SQL checks,
then runs the existing unit and integration suites. It does not deploy an app.

## Prerequisites

- .NET SDK 10.0.402, or a later installed patch in the 10.0.4xx feature band.
  `global.json` uses `latestPatch`; other feature bands and previews are not selected.
- Docker Desktop with Linux containers, Docker Compose, and Git.
- Windows PowerShell 5.1 or PowerShell 7. CI uses PowerShell 7 on Ubuntu 24.04.
- Local Compose environment configured as described in the project setup docs.
  The published PostgreSQL port must bind to 127.0.0.1.

Stop any running API/Dashboard with Ctrl+C before building to avoid locked files.
From the repository root:

```powershell
docker compose up -d --wait postgres
if ($LASTEXITCODE -ne 0) { throw "PostgreSQL could not start." }

.\scripts\verify-project.ps1
```

The command throws at the first failed step. A complete success ends with
`PASS: Build, test DB preparation, SQL checks, unit and integration suites passed.`
No external test connection variable is required.

To prepare the database and run SQL checks without running the .NET suites:

```powershell
.\scripts\verify-project.ps1 -PrepareOnly
```

Prepare-only success is not evidence that the .NET suites passed.

## Database Boundaries

Connection details are read privately from the local Compose service and its
published port. Existing environment connection strings do not choose the target.
Only `ecommerce_analytics_tests` is prepared. The `postgres` administrative DB is
used solely to create that test database if it does not exist. No database is
dropped, truncated, or recreated by this command.

Preparation applies the existing DbUp migrations, verifies that none remain,
reloads the existing REF reference dataset, and checks its exact inventory:
4 customers, 2 categories, 4 products, 7 orders, 11 items; completed sales total
5 orders, 14 units and 650 TRY. The reference seed replaces its own REF records.
Unrelated leftover rows cause a failure and require inspection; the command does
not automatically erase them. Use this database only for automated tests.

Each test-data SQL session checks the exact database name and enables
`ON_ERROR_STOP`. The core/reference checks roll back their fixtures. The Top-N
prepared query and its five isolated scenarios execute in the same psql session.
The shared revenue-summary CLI initializes the materialized view and metadata;
direct REFRESH SQL is not substituted for that runner.

During execution, both AnalyticsDb and AnalyticsTestDb process settings point to
the test DB. The original AnalyticsDb setting is always restored. On success,
AnalyticsTestDb remains set in that PowerShell terminal for subsequent manual
tests; on failure its previous value is restored. No user/machine environment or
appsettings file is changed. A forcibly terminated shell cannot run finally
cleanup, but its process environment does not modify other terminals.

## Execution and Evidence

The pipeline restores and builds Release once with `--no-incremental`, then runs
tests with `--no-build --no-restore`. Integration test collections run serially
because they share mutable fixtures and summary state. Unit tests retain their
normal parallelism. Do not run another writer or test process against this DB
at the same time; serialization applies within this test assembly only.

Each suite must produce a non-empty TRX with all tests passed and zero failures
or skipped tests. There is no fixed total that could conceal newly added tests.
The reference inventory is checked again after the suites to detect leftover
fixture records. No benchmark or load test runs in this pipeline.

UTF-8 evidence is saved under `artifacts/verification/<UTC timestamp>/`:

- Actual SDK/runtime details, Compose version, PostgreSQL version and inventories.
- Per-step exit codes, elapsed times, executed SQL and console output.
- Unit/integration TRX and parsed counts.
- Source HEAD and SHA-256 hashes for setup, workflow, SQL and pipeline sources.
- `summary.json`, with full/prepare-only mode and `RunSucceeded`.

The working source can include local changes beyond HEAD, so keep the source
commit plus the recorded hashes together. Logs do not contain the captured
Compose configuration or connection strings. Review test/exception output
before sharing logs. `artifacts/` is ignored by Git; CI uploads it explicitly.

## GitHub Actions

`.github/workflows/ci.yml` runs on pushes, pull requests and manual dispatch.
It installs the SDK from global.json, starts fresh Compose PostgreSQL on the
disposable runner, and runs `scripts/verify-project.ps1`. CI credentials are
disposable test values; production secrets are not required. The token has only
repository contents read permission. Third-party action revisions are pinned.

Evidence is uploaded on success or failure and retained for seven days. Download
it before expiry if needed. The cleanup step stops Compose without `down -v`.
The hosted runner itself is temporary. A failed, cancelled, timed-out or missing
workflow run is not an accepted verification result.

The PostgreSQL image follows the repository's existing `postgres:18` tag. Actual
server/version information is recorded; this is a reproducible preparation
procedure, not a bit-for-bit frozen container environment.
