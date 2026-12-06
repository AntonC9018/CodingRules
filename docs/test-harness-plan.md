# Test harness plan

Replace most of the seven `*TestFixture.cs` files and ~20 private test helpers with the
`Anton.SourceGeneration.RoslynTesting` builders, extended upstream. Reviewed with working prototypes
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
- **`On(a, b)`** fixes those spans one after another. **`OnAll(scope)`** runs Fix All.
- **`OnSingle()`** fixes the only finding of the rule and fails if there are several. It is for
  theories that receive their source as a plain string, so there is no span to name.
- **`ExpectNoFix(rule, span)`** checks that a finding offers no fix.
- **`Expect…` applies to the code at that point in the chain.** Expected diagnostics must match
  exactly. `ExpectDiagnostic(rule)` without a span is for findings that a fix creates in new code.
- **Nothing is asserted implicitly after a fix.** A step without `Expect…` calls is not checked, and
  compilation is checked only by `ExpectCompiles()`.
- **Nothing runs before `RunAsync`.** It returns the outcome: final text, remaining diagnostics,
  compiler errors and program output.
- **Spans follow the code.** An edit inside a span resizes it. If a fix replaces the span or crosses
  its edge, using it again fails the test. In the demo, running `ExtractKey` first would lose
  `selectors`, because that fix turns the expression body into a block.

The original's final check also runs four other analyzers. The migrated test keeps that with
`WithAdditionalAnalyzers`; the demo omits it, because CR0300 must then be expected along the way.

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
Assert.DoesNotContain("throw", before);
```

After:

```csharp
var outcome = await test
    .Fix(PipelineAnalyzer.ProjectionRule, key).On(overflowing, lazy)
    .ExpectNoDiagnostics()
    .ExpectSameOutput()                 // C.Run() returns the same as in the original source
    .RunAsync();

Assert.Contains("overflow", outcome.OriginalOutput);
Assert.DoesNotContain("throw", outcome.OriginalOutput);
```

### Pinned output

The existing builder, plus a preset and a key. Microsoft testing also checks Fix All in every scope,
the iteration count and that the fixed code compiles.

```csharp
await Fixes.InlineConditions()
    .WithSource(TestCode.Create($$"""
        class C
        {
            bool M(bool a, bool b, bool c, bool d)
                => {{InterpolateDiagnostic("a && b && c && d", InlineConditionAnalyzer.ExcessRule)}};
        }
        """))
    .WithFixedCode(expected, InlineConditionCodeFixProvider.ExpandKey)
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

    // One declaration with exactly one finding. The base class decides whether to expect it.
    protected override PolicyFinding Finding(string typeName)
    {
        var reported = TestSpan.Create("(int, int)");
        var declaration = TestSpan.Create($"class {typeName} {{ {reported} M() => default; }}");
        return new(declaration, reported);
    }

    // Feature-specific tests only.
}
```

The base class runs: skips `.g.cs` files, skips `[GeneratedCode]` types, honours configured
severity, honours scoped `#pragma` and `[SuppressMessage]` without hiding a neighbour.

## Where the code goes

- **Upstream (RoslynTesting 1.1.0):** `RoslynTestProject` and public builder constructors;
  `TestSpan`, with span overloads of `InterpolateDiagnostic` and `ExpectDiagnostic`; the
  immutable fix chain with its `Expect…` methods and `CodeFixOutcome`; a key on `WithFixedCode`;
  `ExpectDiagnostics`; `WithEditorConfig`, `WithAdditionalSource`, `WithAdditionalAnalyzers`,
  `WithAdditionalCodeFixes`.
- **CodingRules (`TestSupport/`):** `Fixes` / `Analyzers` / `Projects` presets, `ConsumerFixture`,
  `Expected`, `FindingMarkers`, `AnalyzerPolicyTests<TAnalyzer>`. It is source linked into both
  test projects; `Fixes` is only in `CodeFixTests`.
- **Left as they are:** cancellation, cached actions, multi-project Fix All, loops over findings
  not known in advance, and tests that inspect the syntax tree. The helpers these need stay.

## Steps

1. Move CodingRules to the published SDK 1.1.1 and drop the manual Pkcs references.
2. Implement the upstream additions with tests; pack RoslynTesting `1.1.0-local.N` into
   `artifacts/local-feed` and select it with `AntonRoslynTestingVersion`.
3. Pilot: Pipeline tests, one pinned test, one consumer fixture, TupleData and SealConcreteClass.
   Show the migrated code before continuing. The pilot stays local, because the feed is gitignored
   and CI can't restore from it.
4. Release upstream (RoslynTesting 1.1.0, SDK 1.1.2) and switch to the published packages.
5. Migrate the remaining families, one commit each.

## Appendix: validated technical notes

- Span tracking: take `Document.GetTextChangesAsync(previous)`. An edit before the span shifts it,
  one after is ignored, one strictly inside resizes it, and any other loses it. Over 272 real fixes
  (611 span checks), no span ended up in the wrong place. `SourceText.GetTextChanges` doesn't work:
  some fixes replace the whole text, which loses every span.
- Points after a fix use `CompilerDiagnostics.None`; otherwise matching diagnostics also asserts
  that the code compiles.
- Microsoft testing ignores a configured `severity = error`. Removing the `ReportDiagnostic.Default`
  entries in an `ApplyCompilationOptions` override fixes it.
- CR1300 reports an additional location, so span and comment expectations ignore additional
  locations. TupleData's bare `// CR0900` comments match by line only.
- Spans and `InterpolateDiagnostic` share one marker counter across all files of a test. A repeated
  number throws.
- `$$"""` sources can't contain `}}`, which the minified tests use; those sources get reformatted.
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
