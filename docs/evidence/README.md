# Historical run evidence

These files record what was run, measured or observed while the CodingRules
analyzers, fixers and package were developed and validated: test totals, package
hashes, candidate provenance, timings, worker details, gate results and dated
validation narratives.

This is **not current policy**. Rule behaviour, decisions, safety boundaries and
open questions live in the main documents under [`docs/`](../spec.md). Counts,
hashes, commit IDs and timings here are snapshots taken at the time and date
given; they go stale as the code changes and must not be read as current
requirements. Content was moved here verbatim where practical, so wording such as
"the final candidate" or "remains deferred" describes the state at that date.

| File | Contents |
| --- | --- |
| [fix-all-performance.md](fix-all-performance.md) | Fix All timing runs, harness samples and package candidate results. |
| [schedulelib-validation-2026-10.md](schedulelib-validation-2026-10.md) | Candidate validation, ScheduleLib rollout counts and package hashes from the follow-up discussion record. |
| [formatting-validation-2026-10.md](formatting-validation-2026-10.md) | Packaged-formatting validation runs, SDK dependency baseline test totals. |
| [dogfood-findjobhelper.md](dogfood-findjobhelper.md) | FindJobHelper WebUI dogfood run logs. |
| [formatting-reuse-research-checks.md](formatting-reuse-research-checks.md) | Source snapshots and disposable experiments behind the formatting reuse research. |
| [ticket-validation-2026-10.md](ticket-validation-2026-10.md) | Per-ticket validation sections and the Review Cycle 3 verification run. |
| [string-formatting-probe.md](string-formatting-probe.md) | Toolchain and harness description of the reduced CR03 probe behind the string-formatting examples. |
