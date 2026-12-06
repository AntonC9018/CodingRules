using Microsoft.CodeAnalysis.CodeFixes;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionInteractionTests
{
    [Fact]
    public async Task ExistingUnrelatedFinalDecisionRemainsVisible()
    {
        var condition = TestSpan.Create("a && b && c && d");
        var ternary = TestSpan.Create("flag ? 1 : 2");
        await Fixes.InlineConditions()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource($$"""
                class C
                {
                    int M(bool a, bool b, bool c, bool d, bool flag)
                    {
                        if ({{condition}}) return 0;
                        return {{ternary}};
                    }
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, ternary)
            .ExpectFixes(InlineConditionAnalyzer.ExcessRule, condition, InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles()
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, ternary)
            .RunAsync();
    }

    [Theory]
    [InlineData(false, InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData(false, InlineConditionCodeFixProvider.ExpandKey)]
    [InlineData(true, InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData(true, InlineConditionCodeFixProvider.ExpandKey)]
    public async Task BothOrdersOfOverlappingReturnFixesTerminate(bool nested, string key)
    {
        var condition = TestSpan.Create("a && b && c && d");
        var source = nested
            ? $$"""
                class C
                {
                    bool M(bool a, bool b, bool c, bool d)
                    {
                        lock (new object())
                        {
                            return {{condition}};
                        }
                    }
                }
                """
            : $$"""
                class C
                {
                    bool M(bool a, bool b, bool c, bool d)
                    {
                        if (!a) return false;
                        return {{condition}};
                    }
                }
                """;
        var returnRule = nested ? NestedReturnDecisionAnalyzer.BooleanRule : ExplicitReturnDecisionAnalyzer.Rule;
        var test = Fixes.InlineConditions()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithAdditionalCodeFixes(new ExplicitReturnDecisionCodeFixProvider(), new NestedReturnDecisionCodeFixProvider())
            .WithSource(source)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectDiagnostic(returnRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.ExcessRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey);

        var conditionFirst = test.Fix(InlineConditionAnalyzer.ExcessRule, key).On(condition);
        if (key == InlineConditionCodeFixProvider.ExtractKey)
        {
            await conditionFirst
                .ExpectDiagnostic(returnRule)
                .Fix(returnRule).OnSingle()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
        }
        else
        {
            await conditionFirst
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
        }

        // The return fix leaves an if condition, which only extraction rewrites.
        await test
            .Fix(returnRule).On(condition)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule)
            .ExpectFixes(InlineConditionAnalyzer.ExcessRule, span: null, InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExtractKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task FixAllReplansNestedSitesSectionsAndNames()
    {
        var first = TestSpan.Create("a && b && c && d");
        var inner = TestSpan.Create("a && b && c && d");
        var outer = TestSpan.Create($"Use({inner}) && b && c");
        var case1 = TestSpan.Create("a && b && c && d");
        var case2 = TestSpan.Create("a && b && c && d");
        var outcome = await Fixes.InlineConditions()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource($$"""
                class C
                {
                    static bool Use(bool x) => x;
                    void M(bool a, bool b, bool c, bool d, int mode)
                    {
                        bool TODO_CONDITION = false;
                        var first = {{first}};
                        if ({{outer}}) { }
                        switch (mode)
                        {
                            case 1: if ({{case1}}) { } break;
                            case 2: if ({{case2}}) { } break;
                        }
                        bool TODO_VARIABLE = TODO_CONDITION;
                    }
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, first)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, outer)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, inner)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, case1)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, case2)
            .Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExtractKey).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.DoesNotContain("a && b && c", outcome.Text);
        Assert.Contains("TODO_CONDITION_1", outcome.Text);
    }

    [Theory]
    [InlineData(FixAllScope.Document, InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData(FixAllScope.Project, InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData(FixAllScope.Solution, InlineConditionCodeFixProvider.ExtractKey)]
    public async Task FixAllRespectsScopeAndCrossFileBindings(FixAllScope scope, string key)
    {
        var mainCondition = TestSpan.Create("a && b && Helper.Check(c)");
        var otherCondition = TestSpan.Create("a && b && Helper.Check(c)");
        const string otherPlainSource = "class D { static bool M(bool a, bool b, bool c) { if (a && b && Helper.Check(c)) { return true; } return false; } }";
        const string helperSource = "static class Helper { public static bool Check(bool value) => value; }";

        var chain = Fixes.InlineConditions()
            .WithSource("class C { static bool M(bool a, bool b, bool c) { if (" + mainCondition + ") { return true; } return false; } }")
            .WithAdditionalSource("Other.cs", "class D { static bool M(bool a, bool b, bool c) { if (" + otherCondition + ") { return true; } return false; } }")
            .WithAdditionalSource("Helper.cs", helperSource)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, mainCondition)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, otherCondition)
            .Fix(InlineConditionAnalyzer.ExcessRule, key).OnAll(scope)
            .ExpectCompiles();

        if (scope == FixAllScope.Document)
        {
            chain = chain.ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, otherCondition);
        }
        else
        {
            chain = chain.ExpectNoDiagnostics();
        }

        var outcome = await chain.RunAsync();
        if (scope == FixAllScope.Document)
        {
            Assert.Equal(otherPlainSource, await outcome.GetTextAsync("Other.cs"));
        }

        Assert.Equal(helperSource, await outcome.GetTextAsync("Helper.cs"));
    }
}
