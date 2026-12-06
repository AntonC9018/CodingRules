# Test harness plan

Replace the seven `*TestFixture.cs` files and ~20 private test helpers with the
`Anton.SourceGeneration.RoslynTesting` builders, extended upstream. Validated by a review agent
on 2026-12-06; technical notes are in the appendix.

## What tests will look like

### Presets (CodingRules, `TestSupport/Fixes.cs`)

```csharp
internal static class Fixes
{
    // The builder constructor becomes public and takes the project.
    public static CodeFixTestBuilder<PipelineAnalyzer, PipelineCodeFixProvider, DefaultVerifier> Pipelines()
        => new(Projects.Preview);

    public static CodeFixTestBuilder<InlineConditionAnalyzer, InlineConditionCodeFixProvider, DefaultVerifier> InlineConditions()
        => new(Projects.CSharp12);
}

internal static class Projects
{
    // Nullable on, offline references from the running .NET, loadable for runtime checks.
    public static readonly RoslynTestProject Preview = RoslynTestProject.RunningPlatform
        .WithLanguageVersion(LanguageVersion.Preview)
        .WithNullable(NullableContextOptions.Enable);

    public static readonly RoslynTestProject CSharp12 = Preview.WithLanguageVersion(LanguageVersion.CSharp12);
}
```

### A fix keeps runtime behaviour

Before (`PipelineRuntimeTests`):

```csharp
var document = PipelineTestFixture.Document(source);
var before = await StatementOperationTestFixture.Run(document);
for (var pass = 0; pass < 3 && (await PipelineTestFixture.Diagnostics(document)).Length != 0; pass++)
    document = await PipelineTestFixture.Fix(document, key);
Assert.Empty(await PipelineTestFixture.Diagnostics(document));
Assert.Equal(before, await StatementOperationTestFixture.Run(document));
```

After:

```csharp
await Fixes.Pipelines()
    .WithSource(source)                 // TestCode with InterpolateDiagnostic markers
    .WithEquivalenceKey(key)
    .WithIterations(3)
    .ExpectNoRemainingDiagnostics()
    .ExpectSameOutput()                 // runs C.Run() before and after
    .ApplyAsync();
```

### Inspecting the result instead of asserting it

`ApplyAsync` asserts only what was declared with `Expect…()`. Everything else is on the outcome.

```csharp
var shapeFirst = await Fixes.Pipelines()
    .WithSource(source)
    .FixingDiagnostic(DiagnosticIds.ExplicitCollectionSelectors)
    .WithEquivalenceKey(PipelineCodeFixProvider.SelectorsKey)
    .ApplyAsync();

Assert.Equal([DiagnosticIds.ComposedProjection], shapeFirst.RemainingDiagnostics.Select(item => item.Id));
Assert.Empty(shapeFirst.CompilerErrors);

var finished = await shapeFirst.ThenApplyAsync(PipelineCodeFixProvider.ExtractKey);
Assert.Empty(finished.RemainingDiagnostics);
```

### Pinned output

Unchanged builder, plus a preset and a key. Microsoft testing also checks Fix All in every scope,
the iteration count and that the fixed code compiles.

```csharp
await Fixes.InlineConditions()
    .WithSource(TestCode.Create($$"""
        class C
        {
            bool M(bool a, bool b, bool c) => {{InterpolateDiagnostic("a && b || c", InlineConditionAnalyzer.MixedRule)}};
        }
        """))
    .WithEquivalenceKey(InlineConditionCodeFixProvider.ExpandKey)
    .WithFixedCode(Expected.Read("InlineCondition.Fixed.cs.txt"))
    .RunAsync();
```

### Analyzer test over a packaged consumer fixture

Consumer fixtures are compiled by real builds, so they keep `// CR1300: text` comments instead of
markup. `FindingMarkers` turns those comments into expected diagnostics.

```csharp
var findings = ConsumerFixture.Read("RepeatedFormatting", "Findings.cs");

await Analyzers.RepeatedFormatting()
    .WithSource(TestCode.Create(findings))
    .WithAdditionalSource("Accepted.cs", ConsumerFixture.Read("RepeatedFormatting", "Accepted.cs"))
    .ExpectDiagnostics(FindingMarkers.Read(findings, DiagnosticIds.RepeatedFormattingCandidate))
    .RunAsync();
```

### Shared analyzer policy tests

```csharp
public sealed class TupleDataAnalyzerTests : AnalyzerPolicyTests<TupleDataAnalyzer>
{
    protected override DiagnosticDescriptor Rule => TupleDataAnalyzer.Rule;

    // One declaration with exactly one finding.
    protected override TestCode Finding(string typeName) => TestCode.Create(
        $"class {typeName} {{ {InterpolateDiagnostic("(int, int)", TupleDataAnalyzer.Rule)} M() => default; }}");

    // Feature-specific tests only.
}
```

The base class runs: skips `.g.cs` files, skips `[GeneratedCode]` types, honours configured
severity, honours scoped `#pragma` and `[SuppressMessage]` without hiding a neighbour.

## Where the code goes

- **Upstream (RoslynTesting 1.1.0):** `RoslynTestProject`, `InProject`, `WithEquivalenceKey`,
  `WithIterations`, `WithAdditionalSource`, `WithAdditionalAnalyzers`, `FixingDiagnostic`,
  `ExpectDiagnostics`, `ExpectFixedDiagnostics`, `ExpectSameOutput`, `ApplyAsync`,
  `CodeFixOutcome`.
- **CodingRules (`TestSupport/`):** `Fixes` / `Analyzers` / `Projects` presets, `ConsumerFixture`,
  `Expected`, `FindingMarkers`, `AnalyzerPolicyTests<TAnalyzer>`.

## Steps

1. Move CodingRules to the published SDK 1.1.1 and drop the manual Pkcs references.
2. Implement the upstream additions with tests; pack RoslynTesting `1.1.0-local.N` into
   `artifacts/local-feed`.
3. Pilot: Pipeline tests, one pinned test, one consumer fixture, TupleData and SealConcreteClass.
   Show the migrated code before continuing.
4. Migrate the remaining families, one commit each.
5. Release upstream (RoslynTesting 1.1.0, SDK 1.1.2) and switch to the published packages.

## Open question

Microsoft testing requires every reported diagnostic to be declared with its id and its exact
location. Current tests mostly check the id only:

```csharp
var document = PipelineTestFixture.Document($"… static object M(int[] xs) => {expression}; …");
Assert.Equal("CR0400", Assert.Single(await PipelineTestFixture.Diagnostics(document)).Id);
```

With the builder, the source marks the reported text with `InterpolateDiagnostic`; a diagnostic
that is missing, extra, or one character off fails the test. Theory rows keep plain strings and
the test body builds the `TestCode`:

```csharp
.WithSource(TestCode.Create(
    $"… static object M(int[] xs) => {InterpolateDiagnostic(expression, PipelineAnalyzer.ProjectionRule)}; …"))
```

That checks more, but each migrated test must know which text the diagnostic covers. Where the
reported span is not the whole interpolated expression, the row needs a separate span argument.
Options:

1. Mark spans everywhere (stronger tests, slower migration).
2. Add an id-only expectation for `ApplyAsync`, `.ExpectDiagnostics(PipelineAnalyzer.ProjectionRule)`
   without a location, used where a test never cared about location; mark spans only in tests
   about where a diagnostic is reported.

## Appendix: validated technical notes

- Offline references: `new ReferenceAssemblies("net10.0")` with the host's trusted platform
  assemblies in `TestState.AdditionalReferences`. The current default downloads the .NET 8
  reference pack.
- Language version, nullable and documentation mode come from overriding `CreateParseOptions` /
  `CreateCompilationOptions`. Microsoft's defaults differ from the current fixtures, so presets set
  them explicitly.
- `ApplyAsync` reuses Microsoft testing's project creation and diagnostic matching through a
  `RunImplAsync` override, so both paths build identical projects.
- `CompilerErrors` includes nullable `CS86xx` warnings, matching today's `Compiles`.
- Fixed and batch states use `MarkupMode.Allow`; otherwise diagnostics marked in fixed code are
  silently ignored.
- Microsoft testing already checks the `<auto-generated>` header and file-level `#pragma` on every
  analyzer test; the policy base class covers only the rest.
- The local feed holds only RoslynTesting prereleases. Repacking SDK 1.1.1 would collide with the
  published one.
