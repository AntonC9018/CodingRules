# Test harness plan

Replace the seven `*TestFixture.cs` files and ~20 private test helpers with the
`Anton.SourceGeneration.RoslynTesting` builders, extended upstream. Technical notes are in
the appendix.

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

### Fixing named spans

A `TestSpan` names a piece of the source. Fixes and expectations refer to it. This is
`PipelineInteractionTests.MaterializerAndStageFixOrdersPreserveEachIndependentOwner`, which checks
that two overlapping findings can be fixed in either order:

```csharp
var projection = TestSpan.Create("x => F(F(F(x)))");
var selectors = TestSpan.Create($"xs.Select({projection}).ToDictionary(x => x)");   // spans can nest

var test = Fixes.Pipelines()
    .WithSource(TestCode.Create($$"""
        using System.Linq;
        class C
        {
            static int F(int x) => x;
            static object M(int[] xs) => {{selectors}};
        }
        """))
    .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
    .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, selectors);

await test
    .Fix(PipelineAnalyzer.SelectorsRule).On(selectors)
    .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
    .Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.ExtractKey).On(projection)
    .ExpectNoDiagnostics()
    .RunAsync();

await test
    .Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.BlockKey).On(projection)
    .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, selectors)
    .Fix(PipelineAnalyzer.SelectorsRule).On(selectors)
    .ExpectNoDiagnostics()
    .RunAsync();
```

- **`Fix` copies.** It leaves `test` unchanged, so both chains start from the original source.
- **`Fix(rule)` or `Fix(rule, key)`.** The key selects the lightbulb option. It is required when the
  rule offers more than one.
- **`On(a, b)`** fixes those spans one after another. **`OnAll()`** runs Fix All.
- **`Expect…` applies to the code at that point in the chain.** Expected diagnostics must match
  exactly. `ExpectDiagnostic(rule)` without a span is for findings that a fix creates in new code.
- **Nothing is asserted implicitly after a fix.** A step without `Expect…` calls is not checked, and
  compilation is checked only by `ExpectCompiles()`.
- **Nothing runs before `RunAsync`.** It returns the outcome: final text, remaining diagnostics,
  compiler errors and program output.
- **Spans follow the code.** An edit inside a span resizes it. If a fix replaces the span or crosses
  its edge, using it again fails the test.

### A fix keeps runtime behaviour

Before (`PipelineRuntimeTests`):

```csharp
var document = PipelineTestFixture.Document(source);
var before = await StatementOperationTestFixture.Run(document);
for (var pass = 0; pass < 3 && (await PipelineTestFixture.Diagnostics(document)).Length != 0; pass++)
    document = await PipelineTestFixture.Fix(document, key);
Assert.Empty(await PipelineTestFixture.Diagnostics(document));
Assert.Equal(before, await StatementOperationTestFixture.Run(document));
Assert.Contains("overflow", before);
```

After:

```csharp
var outcome = await test
    .Fix(PipelineAnalyzer.ProjectionRule, key).On(overflowing, lazy)
    .ExpectNoDiagnostics()
    .ExpectSameOutput()                 // C.Run() returns the same as in the original source
    .RunAsync();

Assert.Contains("overflow", outcome.OriginalOutput);
```

### Pinned output

The existing builder, plus a preset and a key. Microsoft testing also checks Fix All in every scope,
the iteration count and that the fixed code compiles.

```csharp
await Fixes.InlineConditions()
    .WithSource(TestCode.Create($$"""
        class C
        {
            bool M(bool a, bool b, bool c) => {{InterpolateDiagnostic("a && b || c", InlineConditionAnalyzer.MixedRule)}};
        }
        """))
    .WithFixedCode(Expected.Read("InlineCondition.Fixed.cs.txt"), InlineConditionCodeFixProvider.ExpandKey)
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

- **Upstream (RoslynTesting 1.1.0):** `RoslynTestProject` and public builder constructors;
  `TestSpan`, with span overloads of `InterpolateDiagnostic` and `ExpectDiagnostic`; the
  `Fix` / `On` / `OnAll` chain with its `Expect…` methods and `CodeFixOutcome`; a key on
  `WithFixedCode`; `WithAdditionalSource`, `WithAdditionalAnalyzers`, `WithAdditionalCodeFixes`.
- **CodingRules (`TestSupport/`):** `Fixes` / `Analyzers` / `Projects` presets, `ConsumerFixture`,
  `Expected`, `FindingMarkers`, `AnalyzerPolicyTests<TAnalyzer>`.

## Steps

1. Move CodingRules to the published SDK 1.1.1 and drop the manual Pkcs references.
2. Prototype span tracking on real fixes. The chain depends on it, and it is untested.
3. Implement the upstream additions with tests; pack RoslynTesting `1.1.0-local.N` into
   `artifacts/local-feed`.
4. Pilot: Pipeline tests, one pinned test, one consumer fixture, TupleData and SealConcreteClass.
   Show the migrated code before continuing.
5. Migrate the remaining families, one commit each.
6. Release upstream (RoslynTesting 1.1.0, SDK 1.1.2) and switch to the published packages.

## Appendix: validated technical notes

- Offline references: `new ReferenceAssemblies("net10.0")` with the host's trusted platform
  assemblies in `TestState.AdditionalReferences`. The current default downloads the .NET 8
  reference pack.
- Language version, nullable and documentation mode come from overriding `CreateParseOptions` /
  `CreateCompilationOptions`. Microsoft's defaults differ from the current fixtures, so presets set
  them explicitly.
- The fix chain reuses Microsoft testing's project creation and diagnostic matching through a
  `RunImplAsync` override, so both paths build identical projects.
- `CompilerErrors` includes nullable `CS86xx` warnings, matching today's `Compiles`.
- Fixed and batch states use `MarkupMode.Allow`; otherwise diagnostics marked in fixed code are
  silently ignored.
- Microsoft testing already checks the `<auto-generated>` header and file-level `#pragma` on every
  analyzer test; the policy base class covers only the rest.
- The local feed holds only RoslynTesting prereleases. Repacking SDK 1.1.1 would collide with the
  published one.
