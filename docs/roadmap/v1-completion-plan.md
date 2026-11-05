# v1.0 Completion Plan

Updated: 2026-11-05 (Europe/Istanbul).
Verified main baseline: 63fd4389062ddc9de34bec5646206f0177c7397e.
Clean-install candidate: bff5d35427164aa0bdfd0b530538b3666cee2e5d.

## Completed Packages

| Package | Issue | Verified status |
| --- | --- | --- |
| SQL/performance finalization | #43–#46 | Main; M12 closed |
| Liveness/PostgreSQL readiness | #47 | Main; closed |
| Reproducible test preparation and CI | #48 | Main; Windows and Ubuntu verification; closed |
| Documentation and Dashboard demo | #49 | Main; four real pages/five PNGs and bounded cohort CSS correction; closed |

Main [CI run 42054161336](https://github.com/gismo-o/ecommerce-analytics-engine/actions/runs/42054161336)
passed 55 unit and 221 integration tests with zero failures/skips.
The clean-install candidate's
[CI run 42057666817](https://github.com/gismo-o/ecommerce-analytics-engine/actions/runs/42057666817)
also passed the existing suites and release-script syntax validation.

## Final Package — #50

M13 — Operational Readiness (GitHub milestone #14) contains the last package:
clean-install evidence, release documentation and the v1.0.0 tag/release.

The real isolated clean check succeeded at 2026-11-05T16:22:00.9055321Z:
fresh pinned clone, 14-step preparation, dev seed/refresh, eight zero-exit native
commands, ten HTTP 200 checks and successful cleanup. Existing project volumes
were not targeted or deleted. No full .NET suite was repeated manually.

Remaining work is bounded to retaining that evidence, verifying the final
main/CI, publishing the tag/release and closing #50/M13.
The successful check is not rerun for documentation/evidence changes while its
application/database/SDK/installation inputs are unchanged. A change to those
inputs requires review before reusing its result.

[Release notes](../releases/v1.0.0.md),
[verification procedure](../operations/release-check.md) and
[retained evidence](../verification/v1-release/) describe the exact scope.
A tag/release is not claimed published until verified in #50.

## Finish Line and Scope

v1.0 completes when the reviewed main commit has its verified v1.0.0 tag and
GitHub release, evidence is retained, and #50/M13 are closed.
No further analytics feature, benchmark campaign or partition migration is added.
SaaS/tenant isolation, store integrations, authentication and new product features
belong to a separate post-v1 plan.

The earlier 12–20 hour estimate covered all packages after #46; it does not
restart for each remaining step. Current work is the final release package only.
