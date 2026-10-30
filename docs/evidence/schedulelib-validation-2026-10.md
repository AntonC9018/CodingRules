# ScheduleLib follow-up validation records, 2026-10

> Historical run evidence, not current policy. Counts, hashes, timings and commit IDs are snapshots from the dates given. See the [evidence README](README.md).

Candidate validation, rollout inventories and package hashes moved verbatim from
the [ScheduleLib analyzer follow-up](../schedulelib-follow-up.md). Each section
names the original heading. The decisions and implementation issues from the same
passages stay in that document. Packages described here were unpublished
candidates; "pending", "deferred" and "current" are relative to the date of each
passage.

## Slice package-gate status sentences, 2026-10-18 to 2026-10-24

Sentences removed from the "Coverage work to establish" and "Consumer agent guidance" sections.

- Slice 10: "Its packaged consumer test is registered for the final stable candidate; no package validation runs during this ticket."
- Slice 11: "Its package regression is registered for the final stable candidate; package validation and downstream adoption remain separate."
- Slice 12: "Shared positive/accepted consumer fixtures and an isolated package gate are ready for the final stable candidate. Package execution and guidance import remain separate."
- Slice 13: "The isolated package regression is registered for the final stable candidate; package execution remains deferred."
- Slice 07: "Shared unit/package fixtures retain direct initializers, factories, the allowed service receiver chain and lexer handler interpolation. Runtime tests verify guarded lookups, exception timing, lazy enumeration and handler constructor/append gating. The final candidate package/consumer gate remains deferred;"
- Slice 14: "Focused tests exercise export and sample discovery from the declared package layout; final nupkg verification remains deferred until the stable candidate after all tickets."
- Follow-up implementation refinement (pending validation): "These changes await AWS builds/tests; the prior candidate's validation does not cover them."

Sentences removed from `docs/spec.md` when it was restructured by rule family
(original section names in parentheses):

- (Reviewed computations, slice 07) "Final candidate package execution is deferred until all tickets."
- (String concatenation implementation, slice 10) "The shared unit/consumer fixture and final package test are registered; package execution is deferred until the stable candidate after all tickets."
- (Unchanged assignment implementation, slice 11) "Package execution remains reserved for the final stable candidate."
- (Concrete class sealing implementation, slice 13) "Package regression execution is reserved for the final stable candidate after all tickets."

## Validated rollout result — 2026-10-25

Original section "Validated rollout result — 2026-10-25". The paragraph on remaining manual findings (ref-like readers, `in` parameters, Debug.Assert and interpolated-string chain sites, the QuestPDF delegate) stays in the follow-up document.

The `9d24f23` candidate passed all 1,444 analyzer/code-fix/package tests and
all 11 consumer gates on AWS. Its archive SHA-256 is
`c3291f06d0dd381455e1328f552c10d01a88c2a31191d48de09453376702eeb5`.
This validates the decision-function and fluent-chain implementations described
above, rather than leaving their earlier pending-validation note current.

ScheduleLib `d0b7d55` applies the tested source snapshot: both Release rebuilds
pass with zero errors. A completion pass also applies CR0003–CR0006, which were
missing from the initial bulk command; it clears the 111 nested-return findings
exposed by decision extraction. No CR1001 findings remain under the approved
Desktop suppression and implemented API redesigns.

The combined inventory retains 370 source findings (162 exception context,
94 tuple data, 27 conditions, 32 computation steps, 21 decision functions,
22 fluent layout, four contract groups, seven inheritance reviews and one
repeated-formatting candidate), plus 55 dependency-advisory rows. Automatic
passes converge by saved-source hash. Unfiltered ScheduleLib suites reproduce
the same 14 known failures: 712 solution cases and 769 CLI cases; there are
no new failures. The earlier baseline count was 709 / 767, before the new
follow-up coverage. No diagnostics were broadly disabled to obtain these counts.

The consumer's `docs/analyzer-review-2026-10-25.md` records the grouped review
cases, test outcomes, candidate provenance and measured unchanged-run costs.

Original paragraph on the remaining manual findings (kept in the follow-up document with the counts omitted):

The 21 remaining decision-function findings include ref-like readers and `in`
parameters that cannot be captured by the naive local-function rewrite. The
22 chain-layout findings split into 13 caller-expression-sensitive Debug.Assert
sites and nine interpolated-string sites. They remain manual findings, not
newly accepted exceptions. A reflected private QuestPDF delegate with five
arguments is a concrete candidate for the external-signature rationale; no
blanket delegate exemption has been inferred.

## Exception context and guard follow-up — 2026-10-25

Original section "Exception context and guard follow-up — 2026-10-25". The `7fda0eb` paragraph (the approved `ExternalSignature` marker and its limits) stays in the follow-up document; its validation sentences were:

That candidate passes all 1,446
analyzer/code-fix/package tests and all 11 consumer gates on AWS. Its archive
SHA-256 is `79029420d6889484b8eb4f0dc5f243813941e52ee5d0df5a4dcdf99f363468a2`.

The final ScheduleLib source snapshot is `7d235fe`, validated on AWS on
2026-10-26. Both Release rebuilds pass. CR1600, CR0200–CR0203 and CR0500 are
clear; 180 unique source findings remain, with 55 dependency-advisory rows.
The solution's 715 cases and CLI suite's 770 cases retain exactly the same
11 and three baseline failures, and both suites pass when those known cases
are excluded. The verified source was retrieved and byte-compared before the
consumer commits. The grouped examples are in the consumer's
`docs/analyzer-manual-examples-2026-10-25.md`; the package is still unpublished.

## Early-return and data-shape review — 2026-10-26

Original section "Early-return and data-shape review — 2026-10-26". The regression descriptions (flat guards, overloaded negation, 16-input mixed condition) stay in the follow-up document.

Candidate `f2902d4` passes all 1,470 analyzer/code-fix/package tests and all
11 consumer gates on AWS. The archive SHA-256 is
`79972b6df1af48368f3e6e9cff36c01e5dbb858a82c8ba5d59b654a78be7edd6`.

The candidate remains unpublished.

ScheduleLib source `b1c9aed` adopts that candidate and passes both Release
rebuilds and final formatting checks. The full 715-case solution and 770-case
CLI runs retain exactly their 11 and three baseline failures; both filtered
suites pass. The final inventory contains 142 source findings and 55 unchanged
dependency-advisory rows. All 94 tuple sites are migrated; new record
constructions expose additional computation-step findings. Global qualifiers,
owned Google contract findings and the shared timestamp-formatting finding are
clear. The tested 538-file archive was retrieved and byte-compared before
committing. ScheduleLib's `docs/analyzer-readability-cleanup-2026-10-27.md`
records the remaining rule counts and provenance.

## CodeRabbit review of the latest readability changes — 2026-10-27

Original section "CodeRabbit review of the latest readability changes — 2026-10-27". The review outcome and the analyzer-only-regression decision stay in the follow-up document.

The broad PR exceeded CodeRabbit's 100-file limit, so review-only
[PR #35](https://github.com/AntonC9018/CodingRules/pull/35) isolates the latest
28 files from `5751b0e` through `f70b2e2`. All four findings were independently
validated and fixed in `2abd37a`: CR0205 release classification, receiver-wrapper
traversal in the short-chain check, and the earlier initializer and return-rule
spec contradictions. All four review threads are resolved.

Five wrapper regressions failed before the fix; all 18 focused chain tests pass
afterward. Final AWS validation passes all 1,475 solution tests and all 11
consumer gates against a single candidate archive. Its SHA-256 is
`b87e5d8e8d5c87a7ade0dbc3583c15a27ce354c48e2cfb1c64f457bddb81b50a`.
ScheduleLib's two Release rebuilds pass with that candidate, retaining the same
142 source findings and 55 advisory rows. All 538 source hashes match the earlier
full-test snapshot, so the consumer tests were not repeated. The new grouped
review is in ScheduleLib's `docs/analyzer-remaining-clusters-2026-10-27.md`.

## Single construction and deferred CLI design — 2026-10-28

Original section "Single construction and deferred CLI design — 2026-10-28". The decisions stay in the follow-up document.

The stable candidate is CodingRules `97de786`, SHA-256:

```text
ea2022c5760ba614e40003ab4d933d0c48b0fa3921e6f1d5e93ad0936509da7c
```

All 1,488 analyzer/fixer/package cases and 11 consumer gates pass. ScheduleLib
source `9e09740` rebuilds both targets with zero errors, and its 18 website tests
pass. The reviewed CR0300 inventory falls from 62 to 26: 16 arguments across eight
calls that construct two roster inputs, plus the 10 readable assertions already
held for policy review. No ScheduleLib test cases were added.

The local Nix CoreCLR/glibc mismatch persists; restoration and builds
were verified on AWS, with local candidate restoration marked unverified.

## Verified readability candidate — 2026-10-29

Original section "Verified readability candidate — 2026-10-29". The CR0403/CR0806 behaviour description stays in the follow-up document.

The stable candidate source is `0f4cb30ae9dde5dea3307894e6b08bd8f0ec156b`.
Its package SHA-256 is:

```text
fa6d591710e640daea033df4cba2bbd2461e065e67deec09012dd35a8c9d2da2
```

All 1,591 analyzer/fixer/package tests pass: 264 analyzer tests and 1,327 fixer
and package tests. All 12 consumer gates pass against that one archive, including
the new predicate gate. The constant-copy regression fails before the correction;
all 316 focused operation, pipeline, capture and JSON regressions pass afterward.
This candidate remains unpublished. These results supersede the earlier deferred
candidate-validation records for the completed slices.
