# CodingRules guidance for agents

Judgments that analyzers cannot make. A package reference to `Anton.CodingRules` alone does not make
agents read this file. Export it:

```sh
dotnet msbuild <project>.csproj -t:ExportCodingRulesAgentGuidance \
  -p:CodingRulesAgentGuidanceDirectory="$PWD/.codingrules"
```

Add "Read and follow `.codingrules/agent-coding-rules.md`" to the instructions your agent already
loads, commit the export, and re-export after package updates. Export overwrites the file; keep
local policy elsewhere. Details: `agent-guidance/consumer-agent-guidance.md` in the package.

## Review duplication by meaning

A duplication diagnostic (such as CR1300) asks for review, not a shared helper. Share a helper only
when sites express the same operation and policy (an event's start and end timestamps). Keep sites
separate when their meaning or reasons to change differ, even if the code matches (audit vs export
timestamps both using `"o"`): use distinct names or a narrow suppression stating the reason, never a
merge to silence the diagnostic. Infer meaning from code and docs; ask only if still unclear. When
sharing, preserve receiver evaluation, formatting, culture, exceptions and branch timing; never
compute results before their original use.

## Review repeated argument plumbing

Values forwarded together through several calls or layers belong in one cohesive context type or
builder used by every layer, delegates included. Group by shared role and lifetime; never by a
generic argument bag or a partial grouping made to cut parameter count. A static helper's
parameter-count exemption does not skip this review. Preserve per-layer changes and merge policies.

Use a builder when an operation has more than one parameter and at least one has alternative
overload forms, static operations included; one-parameter overloads are fine. Pass cancellation at
execution. CR1001 fixes need manual builder design and caller migration.

## Check builder completeness manually

Before execution, separate required configuration from optional defaults. A helper satisfies
required steps only if it runs them on the same builder on every successful path; read helper bodies
and conditional paths, not names. Keep runtime checks. Add no RequiredStep analyzers, annotations or
staged-builder generators, and do not replace mutable builders with staged ones.

## Render structured message values at reporting boundaries

- Compound reporting messages: pass a named record struct of the data to a reporting boundary that
  renders text and owns localization. A rendered string in a variable is not this. Keep
  machine-readable output unchanged; `ISpanFormattable` is optional.
- `string`, `FormattableString` and custom interpolated-string handlers differ in timing and
  formatting. Keep handler-aware interpolation at its site unless equivalence is proved: handler
  gating, short circuits, hole order, culture, alignment, formats and exceptions.
- A custom-handler append such as `list.Append($"{type} - {t.Value.Span}")` needs no wrapper or
  split.
- Capturing a mutable object does not snapshot it; choose which state the report observes.
- Machine strings need no message record: `const string Pattern = $"*{Extension}";`, or a named
  local function when the extension varies.
- No rule yet requires message records for short messages or file content; analyzer silence is not
  approval either way.

## Preserve accessible exception context

Prefer custom domain exceptions with typed read-only context so handlers never parse messages;
snapshot mutable state that must stay stable. Changing a framework exception type is an API
decision. Eager `base(message)` is the default; a lazy `Message` override is a deliberate choice of
caching, culture and snapshotting. Loggers do not automatically include context properties.

## Review calculation abstractions by meaning

Put a cohesive formula, intact, behind a meaningful function or property (midpoint, inclusive
`Length` for `end - start + 1`); operator count never justifies splitting it. Name intermediates
only for concepts (`gapCount = count - 1`), never to restate operators. Reuse an abstraction only
when types, endpoint conventions and failure behavior match. Preserve numeric types, grouping,
rounding, overflow, evaluation order and exceptions. Keep `array[index++] = item` together unless
you check when the counter changes if the store fails. Nested calls and conditionals inside formulas
stay reviewed.

## Keep generated steps readable

- Extracted conditions: a local function before use, one guard per check, no Boolean result
  variable: `bool IsReady() { if (!a) { return false; } return b; }`. Hand-fixed predicates use
  guard clauses, not Boolean scratch variables.
- After code fixes, `grep -rn TODO_` and rename each placeholder after its domain meaning.
- Drop copies of unchanged locals; keep aliases that clarify a role.
- Never narrow a computation's scope if that delays, repeats or skips observable work.
- Review automatic refactorings. Add no shared API members only for tests.
- Do not invert user-defined operators or floating-point comparisons without proving equivalence.
- Give debug assertions a meaningful message.
