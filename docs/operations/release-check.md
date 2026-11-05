# v1.0.0 Release Check

Issue #50; M13 — Operational Readiness. This is the final bounded v1 package.
No release or tag is created by the verification command.

## What This Checks

- A fresh private-repository clone, pinned to the current candidate HEAD.
- A unique Compose project and its own named volume, on PostgreSQL port 55433.
- The existing prepare-only Release build and SQL/test-DB preparation.
- The documented local dev-connection helper, dev migrations/reference seed and
  shared summary refresh in that isolated project.
- API ports 5356 and Dashboard 5380, liveness/readiness, live/materialized monthly
  reference revenue, four prerendered pages and the scoped CSS/Blazor JS assets.
- Cleanup of only the application's own newly started processes and Compose project.

The current dev/test/benchmark volumes are not targeted. The fresh clone uses
newly generated disposable credentials, stored only in its ignored local .env
and temporary process environment. The original process settings are restored.

## Run Once

Start Docker Desktop. Stop the existing API and Dashboard with Ctrl+C in their
terminals; the shared preparation command checks for running instances.

From the clean candidate checkout, in Windows PowerShell 5.1 or PowerShell 7:

```powershell
.\scripts\verify-release-candidate.ps1
```

The fixed ports 55433, 5356 and 5380 must be free. The command checks them before
creating the new environment. Git must already be authenticated to clone this
private repository; no access token is requested or written by this script.

The script creates a fresh temporary clone and checks out the exact source HEAD.
Do not run from unpublished local commits or with tracked source modifications.
It invokes verify-project.ps1 with PrepareOnly. It does not repeat all .NET
unit/integration suites manually; the normal GitHub Actions run for the reviewed
candidate must separately pass those existing suites.

A complete pass ends with:

```text
PASS: Clean clone, isolated PostgreSQL, preparation, API, summary and four Dashboard routes verified.
```

If any step fails, retain the saved logs and fix the failure before release.
A successful build alone, a partially executed check or a prepare-only summary
alone is not the full release check.

## Evidence and Cleanup

Evidence is saved in the source checkout under
docs/verification/v1-release/<UTC timestamp>/:

- Native clone/migration/seed/refresh/cleanup output.
- API/Dashboard stdout and stderr.
- Copied prepare-only pipeline evidence with SDK/server details and SQL.
- summary.json containing the pinned candidate SHA, 14-step preparation outcome,
  HTTP checks, isolation project/ports and cleanup outcome.

The summary contains no connection strings or generated password. The script
does not dump Compose configuration or copy the fresh .env into evidence.
Review exception/console output before sharing it.

Only processes started by this command are stopped. The unique release Compose
project is stopped without deleting its volume. Its temporary clone and volume
remain for inspection; no automatic down -v or source-data reset occurs.
Do not run several copies of this fixed-port check at the same time.

## Verification Limits

This checks a fresh checkout/build/preparation and HTTP-rendered demo. It is not
an automated browser interaction, viewport/responsive or load test. Existing
real Dashboard screenshots remain in the [demo record](../demo/screenshots/README.md).
This check installs against a new project/volume while reusing the machine's
installed SDK, NuGet cache and available Docker image; it is not a fresh OS test.

The Docker image follows the existing postgres:18 tag; actual versions are
recorded. Existing tests are verified by hosted CI. No benchmark is rerun and
no billion-row or production-readiness capability is claimed.

## Retain the Reviewed Successful Run

The run reviewed in #50 completed successfully at
2026-11-05T16:22:00.9055321Z for candidate
bff5d35427164aa0bdfd0b530538b3666cee2e5d.

After pulling the finalization files on release/v1.0.0, run:

```powershell
.\scripts\prepare-v1-release-evidence.ps1
```

This reads the existing local run and its copied preparation evidence, checks the
eight native results, ten HTTP results and fourteen preparation steps, and
compares installation inputs against the checked candidate. It does not rerun
the clean check, tests or SQL.

Only an evidence ZIP and release-review.json are staged. The ZIP preserves raw
Windows log/SQL bytes so Git line-ending conversion does not change the originals.
Every ZIP entry is compared with the original file's SHA-256 before staging.
The raw run folder remains local/untracked; do not stage it with git add .
No .env or fresh-clone credentials are added to the evidence.

If a run, source input or recorded timestamp differs from the reviewed result,
the helper stops for inspection instead of inventing a successful record.

## Release Order

1. Confirm this candidate's normal CI, including release-script syntax, passed.
2. Run the isolated check once and review the actual summary/logs.
3. Retain the clean-check record and finalize [release notes](../releases/v1.0.0.md).
4. Merge and verify the final main commit. Any source change must be assessed
   before reusing a prior candidate's result.
5. Verify that v1.0.0 is unused, create the annotated tag at the reviewed main
   commit and publish the GitHub release using the finalized notes.
6. Check the tag target/release URL, close #50 and close M13.

These notes and this guide do not assert that the final tag/publication steps are complete.
