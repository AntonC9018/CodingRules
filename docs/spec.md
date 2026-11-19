# Coding rules analyzer spec

Status: accepted for implementation.

The [ScheduleLib follow-up](schedulelib-follow-up.md) records additional reviewed
examples, the coverage-based completion criterion, and pending policy changes,
including separating message data from rendering. Those changes do not imply
that the currently published package already implements them.

## Selected formatting implementation (ScheduleLib slices 02/03)

The consumer package enables upstream RCS0042 for compact bodyless accessors
and RCS1016 for multiline expressions converted to blocks. Simple single-line
arrows and blocks remain accepted. CR0800 moves only already-wrapped trailing
`&&`/`||` to the continuation's beginning, skipping comments/directives that
would move. RCS1016 conservatively excludes arrow-token comments and custom async
return contracts because the upstream fixer is unsafe for those shapes. The
package replaces the common upstream fixer assembly with a CodingRules RCS1016
provider that independently declines these shapes, including in CLI hosts that
bypass diagnostic suppressors.
Other upstream rules and broader binary-operator policies remain disabled.
CR0801 requires every nonempty object initializer, including a single-member
initializer, to place its members on separate lines. CR0802 places a sole
positional constructor argument adjacent to an invocation's opening parenthesis.
CR0806 puts the first argument of a chopped ordinary invocation or constructor
list below the opening parenthesis. A newline after an argument separator
establishes chopping; multiline token contents alone do not. First-position
lambdas and the CR0802 sole-construction form retain their accepted layout.
Record `with` initializers also require a new-line block and trailing comma,
including a single member. Empty object initializers and already adjacent
constructors remain accepted. Comment-separated argument
gaps, directives, invalid syntax and other argument policies are conservative
boundaries. These layout fixes preserve initializer values and implicit
caller-information constants across the final formatted document; affected
layouts remain diagnosed without an automatic fix. Fix All validates edits
sequentially. Operation diagnostics remain independent; ordinary initializer
assignments are accepted as specified below for #19.
[Packaged formatting](formatting.md) defines the precise boundaries,
formatter and CLI configuration, license provenance and verification workflow.

## Source and scope

The source policy is the coding standards section of
[FindJobHelper's `AGENTS.md` at `0f579ef`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/AGENTS.md#coding-standards).
This spec records every rule in that section, including rules that need
judgment and may require a later implementation ticket. The analyzer applies
to hand-written C# in production code, tests, and code generators. It skips
generated code. Diagnostics are warnings by default and may be reconfigured
through `.editorconfig`.

## Rule catalogue

### Compatibility and API design

- Do not preserve backward compatibility by default. Breaking an API and
  updating callers is acceptable unless compatibility is requested. This is a
  decision rule for maintainers; it does not identify a syntax pattern by
  itself.
- Use named arguments when a call has multiple arguments of the same type and
  positional order does not make their roles clear. Ticket 6 mechanically
  requires names for every supplied repeated-type group except its exact
  framework catalogue and explicitly opted-out callees.
- Do not introduce constructor overloads solely to accommodate dependency
  injection or tests. Update the existing constructor and callers, or use a
  builder when several optional configurations justify one.

### Linear operations and conditions

- Keep each statement focused on one conceptual operation.
- An inline `&&` or `||` condition may have two or three simple operands with no
  side effects, such as `!parser.IsEmpty || name is null`. A simple operand
  reads locals, parameters, members, literals, patterns and comparisons.
- Extract a condition with more than three operands, or with side effects,
  into a guard-clause local function defined before its use. Do not stage it
  into a Boolean result variable.
- Hoist an assignment inside a condition into its own statement:
  `c = Compare(a, b); if (c != 0)`. Merge it into a preceding uninitialized
  declaration; never leave a declaration followed by a separate assignment or
  write a chained assignment.
- Do not combine parsing, lookup, conversion, validation, or mutation inside
  one condition. Move repeated alternatives into a helper, loop, or another
  linear form.
- Do not nest one conceptual operation inside the arguments of another.
  Calculate, convert, look up, validate, format, and join before a method or
  constructor call. Review arithmetic and bitwise formulas by meaning: keep a
  cohesive formula intact inside its calculation abstraction, and name useful
  intermediate concepts. Assign conditional expressions to named variables first.
- One argument per call may do simple work inline: a call or method chain on
  one receiver whose own arguments are literals, locals, parameters, member
  reads, arithmetic formulas or lambdas; an interpolation of such values; or a construction of them,
  which may take one such interpolation. `Assert.Empty(Directory.GetFiles(path))`
  and `notices.Add(new("omitted", $"Student: {name}"))` stay inline.
- A simple index offset such as `a[j - 1]` is part of the element access, not a
  calculation.
- A chain lambda whose expression body contains another lambda hides a second
  stage; name it (CR0404). Catalogued predicate nesting stays with CR0403.
- Encode constant UTF-8 text with a `"text"u8` literal rather than
  `Encoding.UTF8.GetBytes("text")` from C# 11 (CR0701).
  A `ReadOnlySpan<byte>` target receives the literal itself. An array stored in
  a `byte[]` variable, field, property or element is not reported. A returned
  array is declared as `byte[] ret = "text"u8.ToArray();` before the return; any
  other array use reads a `TODO_VARIABLE` declared before its statement. The copy
  never appears inline. The fix is declined when it would change caller-argument
  text, or when its inserted declaration would shift the line of a call with
  caller-information defaults.
- Accepted CR0701 limitations: a `ReadOnlySpan<byte>` replacement joins a
  multi-line `GetBytes(...)` call onto one line, which can shift the
  `[CallerLineNumber]` value of a later call. Comments inside the replaced call
  are dropped. An array assigned to a wider type, such as `object`, is still
  reported and read through a `TODO_VARIABLE`.
- Code inside an expression-tree lambda or query clause stays inline; these rules
  neither report nor rewrite it.
- Fixes never alias unchanged receivers or arguments, never hoist literal or
  simple arguments, and add no blank lines around generated code.
- Fixes name extracted symbols `TODO_CONDITION`, `TODO_VARIABLE` and
  `TODO_CALCULATION`, adding `_1`, `_2` on collision. CR1700 reports every
  declared `TODO_` identifier as a warning until it receives a domain name.

### Pipelines and lambdas

- Linear LINQ and similar declarative pipelines are allowed. Prefer simple
  lambdas for their stages.
- A projection requiring several operations should use a block lambda with
  named intermediate values.
- Block lambdas may contain multiple computed locals and nested decisions.
  Extract a local function only when its name or reuse improves readability;
  do not require extraction based on temporary counts or decision nesting.
- Shape final collections explicitly, including named key and value
  selectors when relevant.

### Duplication and semantic distinction

- Review matching computations as candidates for reuse. Matching syntax does
  not establish that the computations represent the same domain concept.
- Factor a genuinely shared operation into a named helper; keep semantically
  distinct operations separate when their meaning or reasons to change differ.
- Agents must make that judgment before acting on a duplication diagnostic.
  The [agent guidance](agent-coding-rules.md) records the review expected in
  this repository and in the intended consumer integration. CR1300 identifies
  the reviewed repeated timestamp formatting as a manual duplication candidate;
  the [recognition boundary](repeated-formatting.md) preserves semantic review.

### Return decisions

- After a conditional early return, later decisions among return outcomes
  should use `if` or `switch` statements with explicit returns. A final
  predicate, nullable expression, or ternary that still chooses among outcomes
  violates the rule, regardless of return type.
- Returning a value already known to represent one outcome is allowed. A return
  ternary requires explicit branches even without a preceding conditional return.
- For a final lookup that may be absent, test the result and return the found
  value in its own branch, then explicitly return the fallback. Match the
  direction of earlier branches that return found values.

### Sentinel returns

- Application-owned functions beyond private helpers should express absence
  or failure in the return type rather than returning a primitive sentinel
  such as `-1`.
- A private helper may use a sentinel. A primitive-returning caller must check
  the helper's result before forwarding its own sentinel explicitly.
- Signatures imposed by dependencies are exempt.

### Text handling

- Prefer spans for text inspection, slicing, and trimming. Accept and return
  spans when the string need not be owned and the lifetime permits it. Create
  a string when ownership is needed.

Ticket 9 implements `CR0700` for immediate Length and non-null constant ordinal
equality inspection of genuine parameterless framework string trims. The
[span assessment](spans.md) records the exact available-API catalogue, safe
synchronous helper rewrite and manual ownership/signature/slicing boundaries.

## Tuple data implementation (ScheduleLib slice 04)

CR0900 implements the settled Q15/Q16 cases as a manual Readability warning:
ordinary tuple method results, ordinary/local method tuple inputs, and stored
tuple elements in arrays, List and ReadOnlySpan. Method results and inputs also
include IEnumerable of tuples. The [tuple data contract](tuple-data.md) records
the exact catalogue and regression evidence. Private ordinary methods remain
included; local-function result declarations are excluded. A collection used by
a local function is not thereby exempt. Deconstruction is not a violation.
Purely local scalar tuples/swaps and other uncatalogued shapes remain outside
the settled detection boundary. Domain naming and API/caller migration require
manual review; CR0900 provides no automatic fix.

## Contract parameter implementation (ScheduleLib slice 05)

CR1000 is a manual Readability warning on locally owned interface methods,
virtual/abstract methods, delegate types and abstract-class constructors with
more than three configuration parameters, counting context but excluding a
trailing framework CancellationToken passed by value. It reports at the
owned declaration; implementations and overrides do not repeat the finding.
Abstract primary constructors are included. Externally imposed signatures are
exempt; ordinary concrete constructors and nonvirtual instance methods remain
outside the count rule. Static functions such as the reviewed Finish/Edit shapes
remain allowed by count. Static abstract/virtual interface members still define
owned contracts. The [contract parameter boundary](contract-parameters.md)
records exact ownership, regression evidence and the package gate. Grouping is
an architectural decision with no automatic fix. Overload/builder and repeated
plumbing policies remain independent.

## Overload configuration implementation (ScheduleLib slice 06)

CR1001 is a manual Readability warning requiring a configuration builder for
methods with more than one parameter and an overload alternative, including
static methods. The approved pair has the same declaring type, name, staticness,
generic arity and parameter count, exactly one differing resolved parameter type,
and matching ref-kinds, params, optional and default presence throughout.
Parameter names may differ. Differing counts and multiple type differences stay
outside initial coverage; one-parameter Parse and builder Output overloads remain
allowed. The [overload configuration boundary](overload-configuration.md) records
symbol comparison, declaration locations, accepted cases and package evidence.
API migration has no automatic fix. Required builder steps remain a manual agent
check with runtime validation; the RequiredStep proposal stays deferred. Broader
repeated plumbing still requires semantic review independent of overload count.

## Reviewed computations (ScheduleLib slice 07)

CR0300/CR0301 cover the non-message A6/A7/A8 constructions and lookup inputs;
CR0203 additionally recognizes the exact framework IServiceProvider.GetService
producer, including its null constant pattern. It names the nullable service
result before testing it, preserving the original short-circuited branch.
Parameterless System.Type.GetGenericArguments is the reviewed metadata exception
to CR0300's ordinary parameterless exemption. CR0301 also names ternaries whose
branches compose catalogued pipeline calls. CR0302 retains its mutation/formatting
policy and also uses the shared metadata-producer fact. No diagnostic ID is
added; the original CR0001 contract stays unchanged. The
[computed-operation boundary](computed-operations.md) records provenance,
same-site params helpers, safety omissions, accepted cases and shared package
fixtures. Final candidate package execution is deferred until all tickets.

## Reviewed compound guards (ScheduleLib slice 08)

CR0201/CR0202/CR0203 cover the reviewed config-result, JSON lookup,
cancellation/authentication and numeric HTTP-status examples. CR0202 resolves
simple type tests and single-constant typed property-pattern subjects. CR0203's
flow expansion supports terminal throw guards; a catch filter that tests an enum
through numeric literals extracts a named predicate using the enum's members
while keeping evaluation inside `when`. No new diagnostic is introduced. The
[compound-condition boundary](compound-conditions.md) records original-source
provenance, exact recognition, accepted invariants, manual review cases and
packaged positive/accepted/runtime regression evidence.

## Primitive sentinel implementation (ticket 8)

The accepted first version proves exactly `int -1` absence from resolved
String/List<T> IndexOf/LastIndexOf, bounded stable SZ-array searches and
private/local identity-forwarding chains. `CR0600` reports one declared
non-private member's return type when a normal sentinel outcome remains
possible; API redesign is manual. `CR0601` reports a locally fixable unchecked
private/local helper result and adds an explicit guard at its original return.
Success-only paths, including throwing on absence, remain allowed. CR0600 owns
an exposed host while enabled; severity-none exposes feasible CR0601 sites.
Actual external interface/override/fixed callback contracts are exempt. All
earlier diagnostic contracts remain independent. [Sentinel documentation](sentinels.md)
records the full evidence, visibility, flow, safety and compilation boundaries.

## String concatenation implementation (ScheduleLib slice 10)

ScheduleLib slice 10 implements `CR1100` for runtime built-in string-only
concatenations. The [interpolation contract](string-concatenation.md) records
the reuse probe, original A10 calls, explicit invariant conversion, static
string binding, handler timing and conservative accepted cases. The shared
unit/consumer fixture and final package test are registered; package execution
is deferred until the stable candidate after all tickets. Broader inline-string
and structured-message policy remains separate and unresolved.

## Unchanged assignment implementation (ScheduleLib slice 11)

CR1200 covers A13/Q13's reflection null preservation and direct current-value
branches for stable local/parameter/current-instance-field storage. Supported
statement, return and property/accessor arrow hosts become explicit conditional
updates with required returns. The [assignment contract](unchanged-assignments.md)
records exact proofs, setter/receiver/alias exclusions, saved-source validation,
and shared positive/accepted/runtime evidence. Package execution remains reserved
for the final stable candidate.

## Concrete class sealing implementation (ScheduleLib slice 13)

CR1400 reviews non-abstract classes for sealing, including public types,
exceptions, virtual members and existing inherited test seams. Adapted MIT
MA0053 source supplies candidate/framework selection; its general inheritor
exclusion is removed to cover A16. The [sealing contract](sealed-classes.md)
records the narrow non-generic attribute/type-forwarding generic variant
exception, concrete external constraints, warning/configuration conventions,
and shared positive/accepted fixtures. Sealing and replacement seam design are
manual; no automatic modifier insertion is offered. Package regression execution
is reserved for the final stable candidate after all tickets.

## Consumer agent guidance (ScheduleLib slice 14)

Each `Anton.CodingRules` version includes the self-contained agent rules, with an
explicit `ExportCodingRulesAgentGuidance` target and a sample repository read
directive. The [consumer import contract](consumer-agent-guidance.md) explains
discovery, updates and preservation of unrelated instructions. A package reference
alone does not cause an agent to read them. The rules record semantic reuse,
repeated plumbing, manual builder completeness, structured reporting and exception
context, plus accepted multiline literals, lexer interpolation and file-glob
construction. Universal interpolation, blanket ordinary-instance grouping and
RequiredStep analysis remain undecided/deferred. No diagnostic, annotation,
generator or downstream ScheduleLib refactor is introduced by this slice.

## Reference cases to verify

These examples come from the linked FindJobHelper branch and serve as
acceptance cases for the return rule.

- [`ApplicationIndexStore.Field`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/ApplicationIndexStore.cs#L200-L210)
  and [`GetField`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/ApplicationIndexStore.cs#L349-L359)
  return a ternary after an earlier guard. Both should warn.
- [`FolderOpener.ParseWslPathOutput`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/FolderOpener.cs#L194-L203)
  has the same shape and should warn.
- [`Program.IsUnsafeFileName`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/Program.cs#L419-L432)
  returns a predicate after two guards and should warn.
- The lone ternary in [`Program.cs`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/Program.cs#L313-L317)
  should warn even without an earlier guard. The explicit final `if` and fallback in
  [`ExperienceDatabaseShadow`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/ExperienceDatabaseShadow.cs#L81-L105)
  should not warn either.
- The private `IndexFor` helper's `-1` fallback in
  [`ApplicationIndexStore`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/src/FindJobHelper.WebUi/ApplicationIndexStore.cs#L363-L373)
  is allowed by the sentinel exception.

## First implementation: explicit return decisions

Diagnostic `CR0001` is a warning by default. It checks block-bodied methods,
accessors, local functions, and lambdas independently. A final top-level return
ternary is a candidate even without an earlier guard. For other compound final
returns, a preceding top-level `if` guard in the same body must have a branch
that returns unconditionally. The analyzer does not treat a return inside a
nested function or deeper control flow as a guard for the containing body.
Generated code is excluded.

After such a guard, the final return is also a candidate when it contains a
null-coalescing expression, boolean predicate or boolean-returning call, or
nullable-returning call. A Boolean property read also chooses an outcome and
requires explicit branches. A plain local, parameter or field return is allowed. Switch expressions
and more complex control flow are deferred to later tickets. The analyzer reports
a candidate only when the code fix can rewrite it without changing evaluation order or
the number of times a subexpression runs.

The fix replaces the final decision with explicit `if` branches and returns.
It must preserve the original values, side effects, and comments. Analyzer
and code-fix tests cover positive cases, negative cases, generated code,
nested function boundaries, and fixes. The local package will also be tested
against the linked FindJobHelper branch without modifying that checkout.

Acceptance tests include:

- A final ternary returning a found value or `null` after a guard reports a
  warning and fixes to an explicit found-value branch and fallback.
- A final boolean predicate or boolean-returning call after a guard reports a
  warning and fixes to explicit `true` and `false` returns.
- A final `??` or nullable-returning call after a guard reports when its
  expression can be evaluated once and rewritten with an explicit fallback.
- The same patterns work in a block-bodied local function, accessor, and
  lambda, without a nested function's guard affecting its parent.
- A lone return ternary reports and fixes to explicit branches without requiring
  an earlier guard. A plain value return, generated code, and a switch expression
  do not report in this ticket. A conditional return inside
  deeper control flow also does not report in this ticket; it reports from
  ticket #2 onward through the nested return decision rules below.
- Fixes preserve comments and do not change the number or order of evaluations
  of calls and property accesses.
- Implicit caller-expression and caller-line values must remain unchanged,
  including indexers and observations in later members. Sites affected by those
  observations stay outside this initial safe-fix diagnostic coverage.

For nullable fallbacks, the fix returns the found value from an `if` branch and
leaves the fallback as the final return. For example, after an earlier guard,
`return value.Length == 0 ? null : value;` becomes
`if (value.Length != 0) return value; return null;` with normal C# block
formatting. The fix may invert the condition to keep this branch direction.

## Nested return decisions (ticket 2)

Diagnostics `CR0003` through `CR0006` report a return whose expression decides
among outcomes when it sits deeper than the function body's top level, for
example inside a `lock`, an `if` or `else` branch, a loop, `try`/`catch`/
`finally`, a `switch` statement case arm, or a nested block. Nesting alone
triggers the warning; a preceding guard is not required. `CR0003` covers
ternaries, `CR0004` null-coalescing expressions, `CR0005` nullable-returning
calls, and `CR0006` boolean predicates and boolean-returning calls. Returns
inside nested function bodies (lambdas, local functions, and anonymous
methods) are not affected by the containing body's scope, and switch-expression
returns are allowed style.

Each rule offers one canonical fix that rewrites the return in place into
explicit `if` statements and returns. The fix preserves evaluation order and
the number of times every subexpression runs, and all generated code is
formatted through the document's `.editorconfig` options. A ternary whose
branch throws, and a null-coalescing expression whose right side throws, are
reported and fix to a guard whose branch throws, followed by a return of the
remaining arm or the saved value. Generated local declarations inserted into
a switch section are wrapped in a block, because all sections of a switch
share one declaration space. Final-position decision returns stay governed by
`CR0001` alone; the nested rules never re-report them. Generated code and the
conservative skips of the first implementation (comments or directives inside
the decision, ref returns, and non-identity return conversions) still apply.

## Inline conditions (ticket 3)

`CR0200` reports mixed built-in Boolean `&&`/`||`; `CR0201` reports more than
three atomic checks, or more than two when one is not a simple side-effect-free
operand; `CR0202` reports two simple checks with different proven
subjects; `CR0203` reports recognized producing/transformation/mutation combined
with validation; `CR0204` reports homogeneous chains of at least three resolved
framework predicates differing in one constant argument. Two repeated
alternatives remain allowed. Overlap selects the highest enabled reason in
this order: mixed, operations, alternatives, length, independent subjects.
Disabling one ID exposes the next enabled reason.

The analyzer covers if conditions, bool/var local initializers, Boolean returns,
expression-bodied methods/accessors/properties/local functions/delegate lambdas,
assignments, Boolean method/constructor arguments, ternary tests, while/for/do
tests, catch filters, switch when guards, and Boolean field/property initializers.
Nested function hosts are independent. Generated code is excluded.

`CR0206` reports an `if` condition that embeds a multiline delegate lambda, including
a LINQ predicate in one arm of a short-circuit condition. Expression-tree lambdas
are exempt. Extract a named predicate or decision while preserving when it runs.
Wrapping a call with a single-line lambda, or using a multiline string literal
within a lambda, does not trigger this rule. The diagnostic has no automatic fix.

Two actions share short-circuit evaluation and reached-leaf lowering: extract a
linear local function first, or expand into guards/statements. A private static
helper adapts member initializers. Filter and pattern variables may bridge to
helpers as stable exact-type parameters, with the call remaining in the filter
or guard. Loop helpers run at every original header/bottom test. For initializer
locals stay in a scoped replacement block. Out-variable and nullable flow may
require expansion alone. Unsafe individual rewrites are omitted. Fix All
replans sites and names sequentially. Fixes honor editorconfig formatting and
retain original call binding, conversions, grouping and evaluation order.

Recognition is conservative: bounds on one scalar, a protecting null guard,
and numeric IsFinite/IsNaN plus one bound are permitted two-check invariants.
Arbitrary same-subject predicates and two unconstrained variables do not prove
an independent invariant. Unknown atomic leaves count structurally but acquire
no operation category. Compound patterns are currently one atomic check.
The catalogue matches actual framework numeric/Guid parsing, Dictionary,
IDictionary and IReadOnlyDictionary TryGetValue, JsonElement.TryGetProperty,
scalar Convert, string trimming/replacement/predicates, and built-in casts or
mutations. It does not infer user method behavior from names.

Expression-tree hosts (including nested arguments inside trees), internal
comments/directives, unresolved/dynamic/nullable/custom logical operators,
unsafe/fixed context moves, labels/gotos, and changed scope/flow are conservative
safety boundaries. Omitted caller-information arguments prohibit affected moves;
explicit original caller constants remain supported. Params, ref/out/in and
location-sensitive argument expansion is omitted when faithful timing cannot
be established. A safe same-site helper remains available where possible.
Nested short-circuit and typed conditional operands lower producers only on
their reached branches; element-index producers keep the receiver and index
evaluation order. Original parentheses survive reinsertion, and fixes are
validated against formatted, reparsed source. Producing operations inside
unsupported lazy shapes, such as null coalescing or conditional access, are
individual conservative skips. Target-typed or throwing conditional operands
and moves that would copy a mutable value-type receiver also remain skips.
A flow-preserving whole-if expansion requires the diagnosed expression to be
that if's condition. A nested Boolean argument depending on the outer guard's
nullable flow is omitted when neither an independent helper nor a rewrite of
the selected argument is safe; it cannot borrow the outer condition's plan.
Frozen return diagnostics retain their classification and may overlap Boolean
returns: extraction leaves an existing return warning available; direct literal
return expansion resolves that same decision. Unrelated return warnings remain.

## Statement operations (ticket 4)

`CR0300` reports operations nested in resolved method, delegate or ordinary
constructor arguments. Count explicitly supplied source arguments: an inner
call/construction with at least one supplied entry is an operation, while
`Use(GetValue())` is allowed. Omitted optional/caller arguments, an implicit
reduced-extension receiver and an empty implicit params collection do not count.
Explicit named, static extension and params entries do count. Parameterless
Trim/ToString remain allowed here; inline-condition diagnostics stay independent.
ScheduleLib slice 07 additionally treats resolved System.Type.GetGenericArguments
as a metadata calculation even without source arguments; unrelated parameterless
factories and service receivers keep their exemption.
The reviewed `Debug.Assert(value.GetType().IsAssignableTo(typeof(T)), message)`
checks remain inline, including the null-guarded form. Recognition requires the
framework Debug, Type and Object symbols, a direct value receiver and `typeof`
input. Other assertion computations, type-producing calls and lookalike APIs
retain their existing analysis.
The reviewed JsonElement `GetProperty` plus scalar reader remains one inline
field read when its receiver and key are direct values. The initial reader
catalogue is GetString, GetBoolean, GetInt32, GetInt64, GetDouble, GetDecimal and
GetArrayLength. A surrounding comparison or calculation still requires named
steps, and computed keys remain analyzed. This preserves the accepted short
JSON assertion examples while reporting the compound file-count comparison.
One simple value may remain inline per containing argument list: a direct
construction, including explicit or target-typed `new(...)`, a call or method
chain on one receiver, or an interpolation. Its own inputs must be literals,
locals, parameters, member reads, `this`, type names or lambdas; a construction
may also take one interpolation of such inputs. Two such composite arguments
in one list both retain CR0300. The allowance does not hide nested calls,
constructors or conditional values inside the value. Arithmetic and bitwise
formulas alone do not require staging, including inside arguments. Fixes leave an
accepted argument in place instead of staging it. Existing parameterless and
initializer boundaries remain unchanged.
Argument staging can preserve an already temporary struct receiver returned by
a by-value call, property getter or construction. A variable, field or ref-return
receiver must retain its original storage; this allowance does not enable copying
such receivers before evaluating arguments that might change them.
Simple constant inputs stay inline when their conversion is identity. Keep
semantically distinct calculations named, and preserve the original evaluation
position of boxing and user-defined conversions; a constant operand alone does not make
those conversions unobservable.
Direct fields, property/index selections and built-in tests remain inline,
without a purity assumption. Arithmetic and bitwise composition are reviewed by
meaning in the shipped agent guidance, rather than diagnosed by operator count.
Nested calls, ordinary string interpolation and consumed embedded mutation retain
their independent checks.

`CR0301` reports an embedded ternary argument or larger consumed value. Entire
named initializers and assignment right sides are compliant except when a
branch composes more than one catalogued pipeline call (for example
Concat/ToArray). Those branch computations receive CR0301 and become explicit
lazy branches; ordinary linear pipelines remain allowed. Simple direct
returns/arrows and switch expressions retain the frozen return policy.
`CR0302` reports consumed embedded mutations and producers consumed by ordinary
string interpolation. Numeric/bitwise operator composition and a producer used
by arithmetic do not trigger CR0302. CR0300 also no longer counts numeric
operators; it still checks nested producers in arguments independently.
Delivery through an assignment, declaration or return is not a second operation.
An increment consumed as an array-write index is reported: both
`values[index++] = item` and `buffer.Values[index++] = item` receive CR0302.
Write to `values[index]`, then increment `index` in a separate statement when the
failure path does not observe the counter. This manual change delays the increment
until a successful write; an automatic fix must preserve the original mutation and
exception timing instead. Separate writes and standalone increments are accepted.
Object-initializer member assignments likewise do not consume their assignment
results. Direct values, empty collections, parameterless factories and calls
such as `TimeSpan.FromMinutes(90)` remain allowed, including nested initializers.
Combined operations on initializer right-hand sides are still analyzed; there
is no initializer-specific EditorConfig option.
One CR03 owner selects the highest enabled feasible reason in the order
CR0301, CR0300, CR0302. Distinct arguments remain distinct roots; safe inner roots
remain available when an outer rewrite is unsafe. Return and condition families
are analyzed independently.

Local-function extraction comes first; statement expansion follows when safe.
The helper contains named linear stages and its zero-argument invocation remains
at the original evaluation site. There is no hidden helper exemption after
saving the source. Typed branch-local assignments retain short-circuit and
ternary laziness. Expansion snapshots the receiver, earlier arguments and their
conversions, assignment location and later arguments in source order. A local
that neither the site nor a closure in its member writes is read in place;
writes from closures in enclosing members are not tracked, and code must not
depend on them. Helpers
adapt loop headers, foreach collections, filters and switch guards without
changing reevaluation or continue timing. Stable unavailable filter/pattern/for
variables can bridge the whole site through exact typed parameters. Field and
auto-property initializers use a private static helper at their original site.
Constructor creation includes readonly structs and target-typed new. The pinned
BOM offsets, CsvField construction, third collection-expression Path element and
Math.Max score multiplication are acceptance cases.

Every reported site has a compiler-layer feasible strategy. The fixer verifies
formatted saved source, compiler diagnostics, original call occurrences,
parameter mapping and staged conversions, and selected/generated-root progress.
Fix All replans current roots and fresh names sequentially and is idempotent.
Analyzer feasibility never replaces a compilation per root.

Constant-required expressions (const declarations, case labels and constant or
relational pattern operands) cannot be staged and are excluded. Runtime arithmetic
formulas likewise remain intact without requiring staging or a suppression.
Expression trees, attributes/base/this constructor initializers, invalid/dynamic
binding, ref-like/pointer/unsafe values, internal comments/directives and labels
or gotos are conservative boundaries. Individual actions are omitted for
mutable receiver copies, ref locations, escaping out-variable scope, narrowed
nullable dependencies, changed caller-information constants, unsupported lazy or
custom/lifted operations, and handler/FormattableString formatting. Expanded
params calls can stay unchanged in same-site helpers; staging a params call is
omitted where allocation timing cannot be proved. Explicit caller constants are
supported. Async operations and multi-hole interpolation containing producers
remain individual safety skips. No accepted host category is excluded wholesale.

Linear Enumerable/Queryable/ImmutableArray pipelines and string.Join over them remain
allowed. Conceptual grouping beyond these mechanical facts remains judgment:
property/index lookups, fluent business APIs, several assignments representing
one state transition, argument count, naming quality and user declarative APIs
are not diagnosed by line length, call counts or guessed method names.

## Pipelines, delegate stages and final shaping (ticket 5)

`CR0400` reports a structurally composed expression projection in a catalogued
delegate selector. Composition uses the existing operation facts: a producer
with explicitly supplied arguments inside another ordinary call, or a producer
consumed by ordinary string interpolation, or a consumed mutation. Direct shaping,
one simple stage and independent simple aggregate components stay allowed.
Arithmetic/bitwise composition alone does not make a projection composed.
Each aggregate component is classified separately. Ordinary constructor
arguments, tuple components and supported settable object initializer values
can be linearized; unsupported individual transformations are omitted.

CR0401 is removed. Block lambda implementations are accepted regardless of their
computed-local count or decision nesting. Naming a stage remains a manual choice.
CR0400 still offers extraction or a block with named intermediate values for
composed expression projections. Ordinary block fixes keep those values directly
in the lambda, rather than adding a helper to avoid a retired rule. A typed helper
is retained for tuple projections when needed to preserve inferred element names.
Neither action evaluates selector work while constructing a lazy pipeline or
changes materialization. Safe member initializers may still use a private helper.

`CR0402` uses actual bound keySelector/elementSelector parameter names. Key-only
overloads receive an explicit identity element selector only through the paired
framework signatures documented in [the catalogue](pipelines.md). Comparer and
source expression order remain intact. Already named explicit selector calls,
ToArray/ToList/ToImmutableArray, query providers and unproved KVP/builder fast
paths remain allowed. Named arguments are sufficient; named selector functions
are optional for simple mappings.

All three are Readability warnings, excluded from generated code and controlled
by ordinary Roslyn severity, pragma and SuppressMessage configuration. CR0402
is independent of stage warnings; existing CR02/CR03/return reporting is unchanged.
Fixers validate formatted, saved and reparsed source, occurrence bindings,
argument mappings, conversions, original stage delegate binding and root
progress. Fix All reparses/replans each edit with fresh names and does not carry
validation annotations into a later pass. Framework definitions are resolved
once per compilation; analyzer feasibility never replaces a compilation.

Containing-method declaration chains are already compliant named linear steps.
Nested calls outside lambdas retain CR0300 ownership, including its parameterless
exemption. General method-region extraction, identifying semantic reuse and
selecting a private-method abstraction remain manual judgment. The bounded
automatic stage rule does not replace those parts of the coding standard.

Arithmetic and bitwise calculation decomposition is a semantic policy in
[agent guidance](agent-coding-rules.md#review-calculation-abstractions-by-meaning).
An existing meaningful helper or property can already be the right abstraction;
operator count is not a reason to expand its formula. Consumed mutations retain
their independent diagnostics, and CR02 logical-condition policy is unchanged.

## Compound and deeply nested predicates (CR0403)

For the resolved framework Enumerable Any, All and Where predicate parameters,
CR0403 requires an expression-bodied predicate to become a block with guard
clauses when it combines built-in `&&` or `||` with another predicate lambda.
The Boolean tree must retain short-circuit order and explicit final outcomes.
Simple nested predicates remain compact through two expression-lambda levels;
a third compact level requires a block or a named stage. Blocks and named stages
break compact nesting. An outer depth finding owns its compact chain so the
same depth excess is not repeated at every ancestor.

Source lookalikes and noncatalogued APIs do not establish this boundary. A safe
fix keeps delegate binding, conversions, nullable flow, captures and caller
information unchanged after formatting and reparsing. When that cannot be
established, the warning remains for a source review. It must not introduce a
Boolean scratch tree or guess a domain-specific function name.

## Constructor overloads (ticket 7)

The constructor-overload policy remains a maintainer judgment without an
analyzer diagnostic. Review why an overload is being introduced: when its
sole purpose is dependency injection or test setup, update the existing
constructor and callers; use a builder when several optional configurations
justify one.

Roslyn exposes [current source, references and bound symbols](https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/work-with-semantics#compilation),
which do not establish why an overload was added or whether it serves a genuine
production construction form. Constructor chaining, defaults, accessibility,
interface parameters and calls observed only in tests do not prove exclusive
test or injection intent. The same signatures and bodies can provide genuine
default or configurable behavior. Whether compatibility was requested also
requires maintainer judgment under the existing compatibility policy; it is
not an automatic exemption from the constructor-overload rule.
[DI constructor selection](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection/overview#constructor-selection-rules)
and an [ActivatorUtilitiesConstructor attribute](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.dependencyinjection.activatorutilitiesconstructorattribute?view=net-10.0)
establish activation behavior, not the sole reason for introducing an overload.

Ticket 7 therefore adds no diagnostic or code fix. Existing rules still apply
independently to constructor calls and bodies, including named arguments.

## Delivery decisions

- Publish the source in the public `AntonC9018/CodingRules` repository.
- Package normal analyzer and code fix consumers, and test diagnostics and
  fixes. The first implementation can use direct package references.
- Implement explicit return decisions and their code fix in the first ticket.
  Track the remaining rule families as GitHub issues linked to this spec.
- After the first implementation passes its tests, identify the dependencies
  needed by a normal analyzer, add the reusable ones to the local
  `Anton.SourceGeneration.Sdk`, and consume that SDK from a local NuGet feed.
- The initial local dependency phase is complete. CI uses published
  SourceGeneration dependencies; [release setup](releases.md) describes the
  manually published GitHub release and exact tested package flow.

## Implementation tickets

[Ticket 1](https://github.com/AntonC9018/CodingRules/issues/1) implements
`CR0001` as described above. Follow-up tickets cover
[conditional returns nested beyond the top level](https://github.com/AntonC9018/CodingRules/issues/2),
[inline conditions](https://github.com/AntonC9018/CodingRules/issues/3),
[statement and argument structure](https://github.com/AntonC9018/CodingRules/issues/4),
[pipelines and lambdas](https://github.com/AntonC9018/CodingRules/issues/5),
[named arguments](https://github.com/AntonC9018/CodingRules/issues/6),
[constructor overloads](https://github.com/AntonC9018/CodingRules/issues/7),
[sentinels](https://github.com/AntonC9018/CodingRules/issues/8), and
[spans](https://github.com/AntonC9018/CodingRules/issues/9). The
compatibility policy stays documented without a diagnostic because no syntax
pattern can establish whether a change needed backward compatibility.

## Named argument roles (ticket 6)

CR0500 implements the accepted supplied repeated-type policy, all explicit call/constructor/attribute hosts, shipped exact-callee annotation and exact canonical declaration-ID registrations. The [named argument contract](named-arguments.md) records grouping, provenance, configuration transport/precedence, pre-warning correspondence proof, saved-source semantic/diagnostic validation and individual safety omissions. Every warning has an Add parameter names action; Fix All supports fresh document/project/solution replanning. Older families remain independent.
ScheduleLib slice 09 adds shared unit/consumer evidence for the pinned A9
target-typed return and ordinary construction, using the existing rule unchanged.
The four string roles receive their bound names; the unique Boolean remains
positional. Scope-expression extraction remains a separate operation concern.

## Follow-up API and formatting decisions (2026-10-24)

- CR1500 requires explicit implementation of non-generic IEnumerable/ICollection/
  IList members when a type implements generic IEnumerable<T>. Members shared
  with a generic interface (such as Count or Clear) retain their generic API.
  Caller migration is manual; merely changing accessibility can break callers.
- CR0803 requires braces for embedded if/else/loop/using/lock/fixed statements,
  preserving else-if chains. CR0804 requires separation after a cast; package
  formatting specifies `csharp_space_after_cast = true`.
- CR1001 accepts builder declaring types and extension receivers, recognizes
  configurable suffixes and `[ConfigurationBuilder]`, excludes the extension
  receiver from the count, and permits one effective parameter. See
  [builder configuration](overload-configuration.md).
- CR0500 accepts Boolean Equals/EqualsN operations and supports exact external
  registrations via assembly attributes or MSBuild. See [named arguments](named-arguments.md).
- CR1600 requests typed read-only exception context. Its opt-in fixer generates
  an internal sealed subtype of the original framework exception, captures simple
  immutable local/parameter values and eagerly renders the original template
  (including alignment/format strings). It changes exact runtime exception type;
  individual API review is required. No Fix All is offered. Custom exception
  types, side-effecting holes and mutable formatting objects remain manual.


### Explicit external reflection signatures

A delegate whose parameter list is imposed by an external member can use
`[ExternalSignature(typeof(ExternalType), "MemberName")]` from CodingRules.Shared.
CR1000 retains ordinary owned-contract findings and accepts only a named
external metadata owner through this marker. Reflection compatibility and the
reason for retaining the signature remain a manual review; the attribute does
not provide a blanket exemption for delegates or multi-parameter adapters.

## Review refinements — 2026-10-26

- All nonempty object initializers expand, including a single member.
- A fluent chain of at most two calls may remain on one line when the full line
  is at most 90 columns. Longer chains wrap. Chopped ordinary argument lists put
  every argument below the opening parenthesis, including the first. Preserve
  the lambda exception and keep a sole positional constructor adjacent to its
  outer call, chopping the constructor's own arguments below `new(` when needed.
  The remaining analyzer/fixer coverage review is tracked in
  [CodingRules #36](https://github.com/AntonC9018/CodingRules/issues/36).
- Return ternaries require explicit if statements even without an earlier guard.
- CR0205 reports else after a terminating return/throw branch. Fixes preserve
  declaration scopes and decline caller-expression-sensitive edits.
- Boolean predicate extraction emits early returns, retaining short-circuit
  evaluation and built-in operator meaning; it does not introduce a mutable
  scratch-variable tree. CR0303 extraction removes redundant else branches.
