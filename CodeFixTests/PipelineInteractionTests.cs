using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class PipelineInteractionTests
{
    [Theory]
    [InlineData(PipelineCodeFixProvider.ExtractKey)]
    [InlineData(PipelineCodeFixProvider.BlockKey)]
    public async Task FrozenOperationsRemainIndependentAndBothFixOrdersProgress(string key)
    {
        var nested = TestSpan.Create("F(F(x))");
        var projection = TestSpan.Create($"x => F({nested})");
        var test = Fixes.Pipelines()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfPipelines())
            .WithAdditionalCodeFixes(new StatementOperationCodeFixProvider())
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static int F(int x) => x;
                    static object M(int[] xs) => xs.Select({{projection}});
                    static bool Other(bool a)
                    {
                        if (a) return false;
                        return a ? true : false;
                    }
                }
                """)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule);

        await test
            .Fix(PipelineAnalyzer.ProjectionRule, key).On(projection)
            .ExpectCompiles()
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule)
            .RunAsync();

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnSingle()
            .ExpectCompiles()
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule)
            .RunAsync();

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).OnSingle()
            .ExpectCompiles()
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule)
            .RunAsync();
    }

    [Theory]
    [InlineData(DiagnosticIds.ComposedProjection, DiagnosticIds.NestedArgumentOperation)]
    [InlineData(DiagnosticIds.NestedArgumentOperation, DiagnosticIds.ComposedProjection)]
    public async Task DisablingOneFamilyLeavesTheOtherEnabled(string disabled, string reported)
    {
        var disabledRule = Rule(disabled);
        var reportedRule = Rule(reported);
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfPipelines())
            .WithSeverity(disabledRule, ReportDiagnostic.Suppress)
            .WithSource("using System.Linq;class C{static int F(int x)=>x;static object M(int[] xs)=>xs.Select(x=>F(F(F(x))));}")
            .ExpectDiagnostic(reportedRule)
            .RunAsync();

        static DiagnosticDescriptor Rule(string id) => id switch
        {
            DiagnosticIds.ComposedProjection => PipelineAnalyzer.ProjectionRule,
            DiagnosticIds.NestedArgumentOperation => StatementOperationAnalyzer.NestedRule,
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, null),
        };
    }

    [Fact]
    public async Task MaterializerAndStageFixOrdersPreserveEachIndependentOwner()
    {
        var nested = TestSpan.Create("F(F(x))");
        var projection = TestSpan.Create($"x => F({nested})");
        var selectors = TestSpan.Create($"xs.Select({projection}).ToDictionary(x => x)");
        var test = Fixes.Pipelines()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfPipelines())
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static int F(int x) => x;
                    static object M(int[] xs) => {{selectors}};
                }
                """)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, selectors)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested);

        await test
            .Fix(PipelineAnalyzer.SelectorsRule).On(selectors)
            .ExpectCompiles()
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.ExtractKey).On(projection)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        await test
            .Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.BlockKey).On(projection)
            .ExpectCompiles()
            .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, selectors)
            .Fix(PipelineAnalyzer.SelectorsRule).On(selectors)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task StageFixAlsoSettlesItsCondition()
    {
        await ConditionalStage()
            .Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.BlockKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    // A top-level ternary exposed by the condition fix belongs to CR0001.
    [Fact]
    public async Task ConditionFixLeavesTheStageToItsOwnFix()
    {
        await ConditionalStage()
            .ExpectFixes(InlineConditionAnalyzer.OperationsRule, span: null, InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.OperationsRule).OnSingle()
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnSingle()
            .ExpectCompiles()
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule)
            .RunAsync();
    }

    [Theory]
    [InlineData("#pragma warning disable CR0400\n", "#pragma warning restore CR0400\n")]
    [InlineData("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Readability\",\"CR0400\",Justification=\"Retain projection\")]\n", "")]
    public async Task OrdinaryDriverSuppressionsRemainScoped(string before, string after)
    {
        var kept = TestSpan.Create("F(F(x))");
        var neighbour = TestSpan.Create("F(F(x))");
        var projection = TestSpan.Create($"x => F({neighbour})");

        await Analyzers.For<PipelineAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(new StatementOperationAnalyzer())
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static int F(int x) => x;
                {{before}}static object Kept(int[] xs) => xs.Select(x => F({{kept}}));
                {{after}}static object Neighbour(int[] xs) => xs.Select({{projection}});
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, kept)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, neighbour)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .RunAsync();
    }

    [Theory]
    [InlineData(PipelineCodeFixProvider.ExtractKey, FixAllScope.Document)]
    [InlineData(PipelineCodeFixProvider.ExtractKey, FixAllScope.Project)]
    [InlineData(PipelineCodeFixProvider.ExtractKey, FixAllScope.Solution)]
    [InlineData(PipelineCodeFixProvider.BlockKey, FixAllScope.Document)]
    [InlineData(PipelineCodeFixProvider.BlockKey, FixAllScope.Project)]
    [InlineData(PipelineCodeFixProvider.BlockKey, FixAllScope.Solution)]
    public async Task FixAllProjectionsHonoursItsScope(string key, FixAllScope scope)
    {
        await FixAllHonoursItsScope(PipelineAnalyzer.ProjectionRule, key, scope, remaining: PipelineAnalyzer.SelectorsRule);
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task FixAllSelectorsHonoursItsScope(FixAllScope scope)
    {
        await FixAllHonoursItsScope(
            PipelineAnalyzer.SelectorsRule,
            PipelineCodeFixProvider.SelectorsKey,
            scope,
            remaining: PipelineAnalyzer.ProjectionRule);
    }

    [Fact]
    public async Task FixAllHonorsCancellation()
    {
        var original = await Fixes.Pipelines()
            .WithSource("using System.Linq;class C{static int F(int x)=>x;static object M(int[] xs)=>xs.Select(x=>F(F(F(x))));}")
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule)
            .RunAsync();
        var provider = new PipelineCodeFixProvider();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new FixAllContext(
            original.Document,
            provider,
            FixAllScope.Document,
            PipelineCodeFixProvider.ExtractKey,
            provider.FixableDiagnosticIds,
            new KnownDiagnostics(original.Diagnostics),
            cancellation.Token);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => action!.GetOperationsAsync(cancellation.Token));
    }

    private static async Task FixAllHonoursItsScope(
        DiagnosticDescriptor rule,
        string key,
        FixAllScope scope,
        DiagnosticDescriptor remaining)
    {
        var main = new ProjectionAndSelectors("C");
        var sameProject = new ProjectionAndSelectors("D");
        var otherProject = new ProjectionAndSelectors("E");
        ProjectionAndSelectors[] outOfScope = scope switch
        {
            FixAllScope.Document => [sameProject, otherProject],
            FixAllScope.Project => [otherProject],
            _ => [],
        };

        var fixedAll = Fixes.Pipelines()
            .WithSource(main.Source)
            .WithAdditionalSource("SameProject.cs", sameProject.Source)
            .WithAdditionalProject("OtherProject.cs", otherProject.Source)
            .Fix(rule, key).OnAll(scope)
            .ExpectCompiles()
            .ExpectDiagnosticCount(remaining, 3);
        await outOfScope
            .Aggregate(fixedAll, (chain, file) => chain.ExpectDiagnostic(rule, file.Find(rule)))
            .RunAsync();
    }

    private static CodeFixTestBuilder<PipelineAnalyzer, PipelineCodeFixProvider, DefaultVerifier> ConditionalStage()
    {
        return Fixes.Pipelines()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfPipelines())
            .WithAdditionalCodeFixes(new InlineConditionCodeFixProvider(), new StatementOperationCodeFixProvider())
            .WithSource("""
                using System.Linq;
                class C
                {
                    static int F(int x) => x;
                    static object M(int[] xs, string text) => xs.Select(x => string.IsNullOrEmpty(text.Trim()) ? F(x) : F(F(F(x))));
                }
                """);
    }

    /// <summary>A file with one finding of each rule.</summary>
    private sealed class ProjectionAndSelectors
    {
        private readonly TestSpan projection = TestSpan.Create("x => F(F(F(x)))");
        private readonly TestSpan selectors;

        public ProjectionAndSelectors(string typeName)
        {
            selectors = TestSpan.Create($"xs.Select({projection}).ToDictionary(x => x)");
            Source = $$"""
                using System.Linq;
                class {{typeName}}
                {
                    static int F(int x) => x;
                    static object M(int[] xs)
                    {
                        int ProjectValue = 1;
                        var first = {{selectors}};
                        var second = xs.Select(x => F(x) + 1);
                        return second;
                    }
                }
                """;
        }

        public string Source { get; }

        public TestSpan Find(DiagnosticDescriptor rule)
        {
            return rule.Id == PipelineAnalyzer.ProjectionRule.Id ? projection : selectors;
        }
    }
}
