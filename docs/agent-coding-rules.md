# CodingRules guidance for agents

Judgments that analyzers cannot make. A package reference to `Anton.CodingRules` alone does not
make agents read this file. Export it:

```sh
dotnet msbuild <project>.csproj -t:ExportCodingRulesAgentGuidance \
  -p:CodingRulesAgentGuidanceDirectory="$PWD/.codingrules"
```

Add "Read and follow `.codingrules/agent-coding-rules.md`" to the instructions your agent already
loads, commit the export, and re-export after package updates. Export overwrites the file; keep
local policy elsewhere.

## Review duplication by meaning

A duplication diagnostic (such as CR1300) asks for review, not a shared helper. Share a helper only
when sites express the same operation and policy; otherwise keep them separate with distinct names
or a narrow suppression stating the reason.

## Review repeated argument plumbing

Carry values forwarded together through several calls or layers in one cohesive type used by every
layer, delegates included. Group by shared role and lifetime; a partial grouping or a generic
argument bag does not count.

Use a builder when an operation has more than one parameter and at least one has alternative
overload forms; one-parameter overloads are fine. Pass cancellation at execution.

## Check builder completeness manually

Before execution, check that every required setting is applied on every successful path, reading
helper bodies. Keep runtime checks; add no RequiredStep analyzers or staged-builder generators.

## Render structured message values at reporting boundaries

Pass compound reporting messages as a named record struct of the data to a reporting boundary that
renders the text. Short messages and machine strings need no record: name a constant file glob as a
`const`, and build a varying one in a named local function.

## Review calculation abstractions by meaning

Operator count never justifies splitting a formula; keep it intact behind a meaningful function or
property. Name an intermediate only when it names a concept, such as `gapCount = count - 1`.

## Keep generated steps readable

- Write extracted conditions and hand-fixed predicates with one guard clause per check and no
  Boolean variable, as a local function defined before use or a block lambda:
  `bool IsReady() { if (!a) { return false; } return b; }`.
- After code fixes, `grep -rn TODO_` and rename each placeholder after its domain meaning.
- Give debug assertions a meaningful message.
