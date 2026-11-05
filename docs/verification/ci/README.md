# CI Verification

Issue: #48 — Automate Test Database Preparation and Build/Test Workflow.
Milestone: M13 — Operational Readiness.

## Local Full Run

Run: `20261105T130444309Z`, Windows, .NET SDK 10.0.402, runtime 10.0.13,
Docker Compose v2.38.1-desktop.1, PostgreSQL 18.6.

| Check | Observed console result |
| --- | --- |
| Release solution build | Zero errors; one existing xUnit2031 warning |
| DbUp migration status | No pending migrations |
| Core/reference SQL | Passed |
| Top-N SQL | Five isolated scenarios passed |
| Shared summary refresh | Succeeded; concurrent mode; snapshot version 15 |
| Unit suite | 55 passed, zero failed/skipped |
| Integration suite | 221 passed, zero failed/skipped |
| Final reference inventory | 4 customers, 2 categories, 4 products, 7 orders, 11 items |
| Completed sales after tests | 5 orders, 14 units, 650 TRY |

`scripts/prepare-reproducible-tests-commit.ps1` reads the saved full-run
summary, checks its 17 zero-exit steps, compares recorded source hashes,
parses both original TRX files and verifies each result, and checks both
reference inventories. It stages only the selected #48 files and creates
`local-verification.json` with the verified counts and evidence hashes.
It does not run the tests again or change the database.

Full local logs/TRX remain in ignored `artifacts/verification/<run>/`.
The compact committed record identifies them by SHA-256; the hash is not
a substitute for the raw file if independent inspection is required.

## GitHub Actions Acceptance

A successful local run does not establish that Linux CI passed. After pushing
the reviewed commit, require a real completed-success workflow and retain its
run URL, commit SHA, test counts and artifact reference here before closing #48.
CI artifacts retain full logs and TRX for seven days; download before expiry
if needed. A failed, missing, cancelled or timed-out run is not accepted.

Merge verification on main is also required before issue closure.

See `docs/operations/test-and-ci.md` for commands, database boundaries and limits.
