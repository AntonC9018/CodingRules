# FindJobHelper WebUI dogfood run

The analyzer package was exercised against FindJobHelper at the pinned commit
`0f579ef650d0f06c7bb04ff7c32b8daf97b65986`, using a temporary MSBuild import in
an isolated copy so the reference checkout stayed clean. The per-run warning
counts, site tables, test totals and package details are in the
[dogfood evidence](evidence/dogfood-findjobhelper.md). This page keeps the
implementation issues the runs exposed and the boundaries they settled.

## Explicit return decisions (CR0001)

The run reported the nullable-ternary, Boolean-predicate and nullable-call final
returns that the spec lists as acceptance cases. The package consumption test
separately restores `Anton.CodingRules` from a fresh cache, verifies that
`CR0001` appears and applies the packaged code fix. (At the time of the run the
lone ternary in `Program.cs` was an accepted exception; the current spec reports
and fixes lone return ternaries.)

## Inline conditions (CR02xx)

- The conservative subject classifier no longer identifies calculated index
  expressions as independent scalar subjects; the earlier development package
  over-reported them.
- Index ranges, `IsFinite` plus a bound, a null check plus `Directory.Exists`
  and two `StartsWith` alternatives produce no CR02xx warning.
- A `Count` check combined with an element-`Length` check is reported because
  the two subjects are distinct. That is a conservative catalogue boundary, not
  a claim about the author's conceptual invariant. No broader semantic intent
  is claimed.
- A nested nullable-argument case previously rewrote its enclosing `if`. It now
  produces no diagnostic when neither action can safely rewrite the selected
  argument. Flow-preserving expansion remains supported for the actual whole-`if`
  root, including mixed trees and producing leaves.
- Nested logical/conditional producer operands and element indices retain
  laziness and grouping. Nested member initializers and constructor/destructor
  arrows have working extraction.
- Filter/`when`, expression-tree, nullable-flow and other individually unsafe
  rewrites stay covered by specific safety tests.

## Span inspection (CR0700)

- Actual package consumers keep their language version and dependencies:
  `netstandard2.0` without `System.Memory` has no CR0700; with `System.Memory`
  4.5.5 it supports `Trim` Length/equality inspection, and the old `params`
  `TrimStart`/`TrimEnd` signatures are omitted. `netstandard2.1` and modern .NET
  support all four fixture roots.
- Owned-result cases (`Field`/`GetField`, `SelectErrorOutput`), dictionary
  strings, deferred/iterator owned fields and existing spans retain their
  ownership and lifetime contracts and stay negative.
- The fixer's occurrence audit preserves unrelated diagnostics when it removes
  the selected temporary trim.
- The runtime probe preserves empty, non-empty, Unicode, NUL and surrogate
  results and the null receiver's `NullReferenceException`. It shows the
  selected temporary materialization is removed; it does not claim a universal
  allocation or throughput improvement.
