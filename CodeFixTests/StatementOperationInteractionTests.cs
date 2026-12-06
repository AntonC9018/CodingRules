using Microsoft.CodeAnalysis.CodeFixes;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class StatementOperationInteractionTests
{
    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    public async Task ConditionOverlapTerminatesInEitherOrder(string key)
    {
        var overlap = TestSpan.Create("string.IsNullOrEmpty(text.Trim())");
        var test = Fixes.StatementOperations()
            .WithAdditionalAnalyzers(new InlineConditionAnalyzer())
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithAdditionalCodeFixes(new InlineConditionCodeFixProvider())
            .WithSource($$"""
                class C
                {
                    static bool Use(bool x) => x;
                    static bool M(string text) => Use({{overlap}});
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, overlap)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, overlap)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                overlap,
                InlineConditionCodeFixProvider.ExtractKey);

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, key).On(overlap)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        await test
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).On(overlap)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    public async Task UnrelatedFrozenWarningsRemainVisible(string key)
    {
        var nested = TestSpan.Create("Get(Get(1))");
        var excess = TestSpan.Create("a&&b&&c&&d");
        var ternary = TestSpan.Create("a ? 2 : 3");
        var source = $$"""
            class C
            {
                static int Get(int x) => x;
                static int Use(int x) => x;
                static int M(bool a, bool b, bool c, bool d)
                {
                    var value = Use({{nested}});
                    if ({{excess}}) return value;
                    return {{ternary}};
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithAdditionalAnalyzers(new InlineConditionAnalyzer())
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource(source)
            .Fix(StatementOperationAnalyzer.NestedRule, key).On(nested)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, excess)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, ternary)
            .RunAsync();
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    public async Task FixAllReplansNamesSectionsAndSavedSourceAndIsIdempotent(string key)
    {
        const string source = """
            class C
            {
                static int Get(int x) => x;
                static int Use(int x) => x;
                static void M(int mode)
                {
                    int operationValue = 1;
                    int CalculateValue = 2;
                    for (int i=0; i<1; i++) Use(Get(Get(i)));
                    var first = Use(Get(Get(CalculateValue)));
                    switch (mode)
                    {
                        case 1: var one = Use(Get(Get(1))); break;
                        case 2: var two = Use(Get(Get(2))); break;
                    }
                    Use(operationValue);
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .Fix(StatementOperationAnalyzer.NestedRule, key).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData(FixAllScope.Document, StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(FixAllScope.Project, StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(FixAllScope.Solution, StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(FixAllScope.Document, StatementOperationCodeFixProvider.ExpandKey)]
    [InlineData(FixAllScope.Project, StatementOperationCodeFixProvider.ExpandKey)]
    [InlineData(FixAllScope.Solution, StatementOperationCodeFixProvider.ExpandKey)]
    public async Task FixAllRespectsScopeAndCrossFileBindings(FixAllScope scope, string key)
    {
        var mainSpan = TestSpan.Create("Helper.Get(Helper.Get(input))");
        var otherSpan = TestSpan.Create("Helper.Get(Helper.Get(input))");
        const string otherPlain = "class D { static int M(int input) => Helper.Use(Helper.Get(Helper.Get(input))); }";
        const string helperSource = "static class Helper { public static int Get(int input) => input + 1; public static int Use(int input) => input; }";
        var chain = Fixes.StatementOperations()
            .WithSource($"class C {{ static int M(int input) => Helper.Use({mainSpan}); }}")
            .WithAdditionalSource("Other.cs", $"class D {{ static int M(int input) => Helper.Use({otherSpan}); }}")
            .WithAdditionalSource("Helper.cs", helperSource)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, mainSpan)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, otherSpan)
            .Fix(StatementOperationAnalyzer.NestedRule, key).OnAll(scope)
            .ExpectCompiles();

        if (scope == FixAllScope.Document)
        {
            chain = chain.ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, otherSpan);
        }
        else
        {
            chain = chain.ExpectNoDiagnostics();
        }

        var outcome = await chain.RunAsync();
        if (scope == FixAllScope.Document)
        {
            Assert.Equal(otherPlain, await outcome.GetTextAsync("Other.cs"));
        }

        Assert.Equal(helperSource, await outcome.GetTextAsync("Helper.cs"));
    }
}
