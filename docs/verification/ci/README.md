# CI Verification

Issue: #48 — Automate Test Database Preparation and Build/Test Workflow.
Milestone: M13 — Operational Readiness.

## Verified Runs

| Environment | Run | Unit | Integration | Result |
| --- | --- | ---: | ---: | --- |
| Windows local | 20261105T130444309Z | 55 | 221 | All passed; no failures/skips |
| Ubuntu GitHub Actions | 42042289925, attempt 1 | 55 | 221 | Completed success; no failures/skips |

The local run used SDK 10.0.402/runtime 10.0.13 and Compose v2.38.1-desktop.1.
The hosted run used SDK 10.0.403/runtime 10.0.14 and Compose v2.38.2 on
Ubuntu 24.04.5. Both used PostgreSQL 18.6. The hosted SDK follows the configured
`latestPatch` policy within the 10.0.4xx feature band; it is not an exact 402 pin.

Both runs built Release successfully with one existing xUnit2031 warning and
zero errors. Migrations, core/reference SQL and five Top-N scenarios passed.
The shared summary runner initialized/refreshed the snapshot. Final inventory
remained 4 customers, 2 categories, 4 products, 7 orders and 11 items, with
completed totals of 5 orders, 14 units and 650 TRY.

## Hosted Evidence

- [Successful workflow run](https://github.com/gismo-o/ecommerce-analytics-engine/actions/runs/42042289925)
- Tested commit: `8b371022baa57fd89e2aec3dc0d43077d2506681`
- Job: `127295931196`; every listed step, including artifact upload and cleanup, succeeded.
- Pipeline evidence run: `20261105T141000478Z`; 17 steps with exit code zero.
- Original artifact: `verification-42042289925-1`, ID `13423136050`, 85,591 bytes.
- Artifact SHA-256: `dc1121b1fc5ce3ce9856fd03dceca62e7133a0dce22ddf4a24fcac5b439f26cf`.

The artifact digest was checked against the downloaded ZIP. Its 29 original
files are retained byte-for-byte under `github-42042289925/`, including both
TRX files, executed SQL, console output and pipeline summary. The two TRX files
were independently parsed: 55 and 221 result elements, all `Passed`. The summary
HEAD, step exit codes, recorded source hashes and before/after inventories were
also checked. `github-run.json` records run/job/artifact metadata;
`evidence-sha256.json` records hashes of the 29 originals plus that metadata file.
The manifest does not hash itself. The original downloadable GitHub artifact
expires on 2026-11-12; the committed snapshot retains the evidence afterward.

The successful hosted run above establishes execution for the tested commit.

## Local Evidence and Merge

`local-verification.json` retains the earlier Windows verification and hashes.
Its GitHub-pending field describes the point when that local record was created;
the hosted evidence above supersedes that historical workflow status.
Local full logs remain in ignored `artifacts/verification/20261105T130444309Z/`.

The evidence commit changes documentation, retained evidence and its staging
helper only. Application, test, database, SDK and workflow sources must remain
identical to the tested commit. No additional manual test run is required for
this record. Pushing the merged result to main triggers the normal CI workflow.
Main ancestry and merge verification are tracked separately in issue #48 before closure.

See `docs/operations/test-and-ci.md` for commands, database boundaries and limits.
