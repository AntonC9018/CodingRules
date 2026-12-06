# Test harness plan

Status: validated with changes (2026-12-06). Covers clusters 1 and 2 of the
test-suite review: one shared harness instead of seven per-feature fixtures and
~20 private helpers, and a shared analyzer-policy base class.

## Decision

Extend the existing `Anton.SourceGeneration.RoslynTesting` builders
(`AnalyzerTestBuilder`, `CodeFixTestBuilder`, `TestCode`, `InterpolateDiagnostic`)
in the SourceGenerators repository instead of writing a parallel harness here.
They wrap Microsoft.CodeAnalysis.Testing 1.1.4, which already provides project
state (`TestState`), action selection (`CodeFixEquivalenceKey`), Fix All
verification in document/project/solution scope, exact iteration counts, a
reparse check of the fixed tree, multi-project state and compiler-error checks.

Both builder paths create projects through Microsoft testing's own project
creation. Nothing builds a separate `AdhocWorkspace`, so the pinned and the
outcome path cannot drift apart.

General-purpose additions go upstream. CodingRules keeps only its presets,
consumer-fixture helpers and the analyzer-policy base class.

## Upstream additions (RoslynTesting 1.1.0)

Repository: `~/temp/SourceGenerators`, branch `feature/roslyntesting-projects-outcomes`.
Upstream builds with C# 12 (`build/sdk.props`).

1. `RoslynTestProject`: immutable, reusable project configuration, applied by a
   private `CSharpCodeFixTest` / `CSharpAnalyzerTest` subclass inside each builder.
   - Parse and compilation options through the protected `CreateParseOptions()` /
     `CreateCompilationOptions()` overrides: `WithLanguageVersion`, `WithNullable`,
     `WithDocumentationMode`, `WithSeverity`. Every option is explicit, because
     Microsoft defaults (C# 12, documentation `Diagnose`, nullable off) differ from
     the current fixtures (Preview or C# 12, `Parse`, nullable on).
   - `WithEditorConfig`, `WithGlobalOption` through `TestState.AnalyzerConfigFiles`.
   - `WithReference(Type | MetadataReference)` through `TestState.AdditionalReferences`.
   - `WithReferenceSet(RoslynReferenceSet)`: `MicrosoftDefault` (current behaviour,
     downloads `Microsoft.NETCore.App.Ref` 8.0) or `RunningPlatform`
     (`new ReferenceAssemblies("net10.0")` resolving no packages, plus the host's
     trusted platform assemblies as additional references: offline, and loadable for
     runtime checks). Verified offline in the validation probe.
2. Builder configuration, on both builders: `InProject(RoslynTestProject)`,
   `WithAdditionalSource(path, text)`, `WithAdditionalAnalyzers(params DiagnosticAnalyzer[])`
   (via `GetDiagnosticAnalyzers()`), `ExpectDiagnostics(IEnumerable<DiagnosticResult>)`
   for the source state.
   Code fix builder only: `WithEquivalenceKey(string)`, `WithIterations(int)`,
   `ExpectFixedDiagnostics(...)`. The builder sets `MarkupMode.Allow` on the fixed and
   batch states, so diagnostics marked in fixed code are verified, not ignored.
3. Pinned path (`RunAsync`, existing). It keeps Microsoft testing's implicit checks
   (compiler errors, Fix All scopes, iteration count, reparse). These are part of
   pinning an exact result and are documented as such; the outcome path asserts
   nothing implicitly. New: `ExpectSameOutput(entryPoint = "C.Run")`, which requires
   `RunningPlatform`, compiles source and fixed text, invokes the static
   string-returning entry point in a collectible load context and compares.
4. Outcome path (`ApplyAsync`, new) for tests that check properties instead of
   pinning the fixed text. A `CSharpCodeFixTest` subclass overrides `RunImplAsync`:
   it processes markup, calls the protected `CreateProjectAsync` and
   `VerifyDiagnosticsAsync` (same matching and messages as the pinned path), selects
   the diagnostic (`FixingDiagnostic(int index)` or `FixingDiagnostic(string id)`,
   default the first) and the action (`WithEquivalenceKey`, or the only action),
   applies it and returns a `CodeFixOutcome`.
   - `CodeFixOutcome`: `Original`, `Fixed` (saved: reparsed from text),
     `CompilerErrors` (errors plus nullable `CS86xx` warnings, matching today's
     `Compiles`), `RemainingDiagnostics`, `RunAsync(Document)`, and
     `ThenApplyAsync(key, id)` to continue fixing from `Fixed` without markers.
   - `WithIterations(n)` also applies to `ApplyAsync`: keep applying until no
     fixable diagnostic remains, failing after `n` passes.
   - Declared expectations, checked inside `ApplyAsync`: `ExpectCompiles()`,
     `ExpectNoRemainingDiagnostics()`, `ExpectSameOutput()`.
   - `ApplyEachActionAsync()`: one outcome per offered action.
   - Accepts `TestCode` markers and Microsoft markup strings (`{|CR0300:text|}`) so
     `[InlineData]` rows can carry expectations.
5. Tests: new `source/SourceGeneration.RoslynTesting.Tests` (added to
   `SourceGenerators.slnx`) with a probe analyzer/fix covering every addition.
   `tests/SdkConsumer/RoslynTesting` probe gets one `ApplyAsync` test and its pinned
   version is bumped; `build/test-sdk-consumer.sh` stops hardcoding 1.0.1.
   README and `docs/testing-dependencies.md` updated. ADR in `docs/adr`: the outcome
   path reuses Microsoft testing's project creation.
6. Version 1.1.0 (additive). Same upstream PR: SDK 1.1.2 with default
   `AntonRoslynTestingVersion` 1.1.0.

## Local feed

- First, without the local feed: move CodingRules to the published SDK 1.1.1
  (RoslynTesting 1.0.1, patched `System.Security.Cryptography.Pkcs`) and delete the
  two manual Pkcs references. Build green, no test changes.
- Extend `build/prepare-local-sdk.sh` with a helper-only mode and a version
  argument: pack only RoslynTesting as `1.1.0-local.N` (`-p:Version=`) into
  `artifacts/local-feed`, and clear its cached copy. Repacking the SDK as 1.1.1 would
  collide with the published 1.1.1.
- CodingRules sets `AntonRoslynTestingVersion` in `Directory.Build.props`.
  Bump `N` on every repack; restores currently use both `~/.nuget/packages` and
  `artifacts/nuget-packages`, so a stale version could come from either cache.

## CodingRules side

- `TestSupport/` (linked into both test projects): `Projects` presets (each with
  its language version, nullable on, documentation `Parse`, `RunningPlatform`;
  `NamedArguments` adds the attribute reference), named analyzer sets replacing the
  `all:` / `includeReturns:` flags, `ConsumerFixture.Read(folder, file)`,
  `FindingMarkers.Read(source, id)` (turns `// CRxxxx: text` comments in packaged
  consumer fixtures into `DiagnosticResult`s).
- `AnalyzerPolicyTests<TAnalyzer>`: abstract base class holding only what
  Microsoft testing does not already check on every test (it already checks the
  `<auto-generated>` header and file-level `#pragma`): `.g.cs` paths,
  `[GeneratedCode]`, scoped pragma / `SuppressMessage` without hiding neighbours, and
  severity configuration. Each analyzer test class inherits it and supplies the rule
  and a finding template.
- Remove: the seven `*TestFixture.cs` files, per-class `References` / `Analyze` /
  `Text` / `Fixture` helpers, hand-written Fix All diagnostic providers, convergence
  loops and multi-project solution builders.

## Order

1. CodingRules on published SDK 1.1.1.
2. Upstream implementation, tests, README, ADR; pack `1.1.0-local.1`.
3. CodingRules on the local RoslynTesting; build green with no test changes.
4. Pilot, then show the user the resulting code before continuing:
   - outcome path: the Pipeline family (6 files + fixture);
   - pinned path: one StatementOperation or InlineCondition test with an
     `Expected/*.Fixed.cs.txt`, and one consumer fixture through `FindingMarkers`;
   - policy base class: TupleData and SealConcreteClass analyzer tests.
   Measure pilot test time against the current timings.
5. Migrate remaining families, one commit per family, focused tests per commit.
6. Delete the fixtures; full suite (excluding package tests) green; package gates
   once at the end.
7. Upstream PR and release; switch CodingRules to the published 1.1.0 and drop the
   local feed version.

## Behaviour changes to review during migration

- Fixture-embedded assertions (InlineCondition "Extract is first", CompoundPredicate
  `BlockKey`, Span "exactly one action", `[ExportCodeFixProvider]`) become one
  explicit test each; cluster 4 decides whether they stay.
- Outcome-path tests check compilation only through an explicit `ExpectCompiles()`
  or `outcome.CompilerErrors`.
- Hand-written Fix All scope tests rely on Microsoft testing's scope verification;
  any scope-specific assertion it does not cover stays explicit.
- Existing builder tests (NestedReturnDecision, ExplicitReturnDecision) move to
  `RunningPlatform` references: offline and net10 instead of net8.
- Diagnostic ordering is the library's (path, position); default file paths become
  `/0/Test0.cs`.
