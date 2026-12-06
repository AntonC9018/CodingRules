using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SentinelInteractionTests
{
    [Fact]
    public async Task EarlierFamiliesRemainIndependentAfterTheSentinelFix()
    {
        var indexArgs = TestSpan.Create("('x', start, count)");
        var forwardArgs = TestSpan.Create("(text, 0, 1)");
        var forward = TestSpan.Create($"Search{forwardArgs}");
        var returnRule = TestSpan.Create("b && a");
        var nested = TestSpan.Create("a ? 1 : 2");
        var condition = TestSpan.Create("a && b && c && d");
        var operation = TestSpan.Create("Get(Get(1))");
        var pipelineNested = TestSpan.Create("Get(Get(x))");
        var pipeline = TestSpan.Create($"x => Get({pipelineNested})");
        var names = TestSpan.Create("(1, 2)");
        var source = $$"""
            using System.Linq;
            class C
            {
                static int Search(string text, int start, int count) => text.IndexOf{{indexArgs}};
                static int Forward(string text) => {{forward}};
                static bool ReturnRule(bool a, bool b) { if (a) return true; return {{returnRule}}; }
                static int Nested(bool a) { if (a) { return {{nested}}; } return 0; }
                static bool Condition(bool a, bool b, bool c, bool d) => {{condition}};
                static int Get(int a) => a;
                static void Use(int a) { }
                static void Operations() => Use({{operation}});
                static object Pipeline(int[] values) => values.Select({{pipeline}}).ToArray();
                static void SameType(int first, int second) { }
                static void Names() => SameType{{names}};
            }
            """;

        await Fixes.Sentinels()
            .WithAdditionalAnalyzers([new NamedArgumentAnalyzer(), .. RelatedAnalyzers.OfCompoundPredicates()])
            .WithSource(source)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, indexArgs)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, forward)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, forwardArgs)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, returnRule)
            .ExpectDiagnostic(NestedReturnDecisionAnalyzer.TernaryRule, nested)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, operation)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, pipelineNested)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, pipeline)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, names)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule).On(forward)
            .ExpectCompiles()
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, indexArgs)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, returnRule)
            .ExpectDiagnostic(NestedReturnDecisionAnalyzer.TernaryRule, nested)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, operation)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, pipelineNested)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, pipeline)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, names)
            .RunAsync();
    }

    [Fact]
    public async Task CatalogueDoesNotTrustSourceFrameworkLookalikes()
    {
        await Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview)
            .WithSource(
                "namespace System.Collections.Generic { class List<T> { public int IndexOf(T value) => -1; } } "
                + "class C { public int Find() => new System.Collections.Generic.List<string>().IndexOf(\"x\"); }")
            .RunAsync();
    }
}
