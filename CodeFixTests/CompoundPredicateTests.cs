using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class CompoundPredicateTests
{
    private const string Prelude = "using System.Linq; class C { static bool IsLab(int id) => id > 0; ";

    [Theory]
    [InlineData("ids.Any(id => IsLab(id) && parents.Any(parent => parent == id))")]
    [InlineData("ids.All(id => IsLab(id) || parents.All(parent => parent == id))")]
    [InlineData("ids.Where(id => IsLab(id) && parents.Where(parent => parent == id).Any()).Any()")]
    [InlineData("ids.Where((id, index) => index > 0 && parents.Any(parent => parent == id)).Any()")]
    [InlineData("Enumerable.Any(source: ids, predicate: id => IsLab(id) && Enumerable.Any(parents, parent => parent == id))")]
    [InlineData("ids.Any((int id) => IsLab(id) && parents.Any(parent => parent == id))")]
    [InlineData("ids.Any(id => IsLab(id) && parents.Any(parent => { return parent == id; }))")]
    public async Task FrameworkCompoundPredicatesUseGuards(string query)
    {
        var outcome = await Fixes.CompoundPredicates()
            .WithSource(Prelude + "static bool M(int[] ids, int[] parents) => " + query + ";}")
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, span: null, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var outer = root.DescendantNodes().OfType<LambdaExpressionSyntax>().First();
        var body = Assert.IsType<BlockSyntax>(outer.Body);
        Assert.True(body.Statements.Count >= 3);
        Assert.DoesNotContain(
            body.DescendantNodes(),
            node => node is LocalFunctionStatementSyntax or LocalDeclarationStatementSyntax or ElseClauseSyntax);
        Assert.Equal(
            query.Contains("||") ? "return false;" : "return true;",
            body.Statements.Last().ToString());
    }

    [Theory]
    [InlineData("ids.Any(id => parents.Any(parent => parent == id))")]
    [InlineData("ids.Any(id => IsLab(id) && id > 0)")]
    [InlineData("ids.Any(id => IsLab(id) && parents.Any())")]
    [InlineData("ids.Any(id => IsLab(id) && parents.Any(IsLab))")]
    [InlineData("ids.Any(id => { if (!IsLab(id)) { return false; } return parents.Any(parent => parent == id); })")]
    [InlineData("ids.AsQueryable().Any(id => IsLab(id) && parents.Any(parent => parent == id))")]
    public async Task SimpleNestingAndOtherPredicateShapesRemainAccepted(string query)
    {
        await ExpectAccepted(Prelude + "static bool M(int[] ids, int[] parents) => " + query + ";}");
    }

    [Fact]
    public async Task DescendantLambdaOwnsItsCompoundDecision()
    {
        var inner = TestSpan.Create("parent => IsLab(parent) && ids.Any(child => child == id)");
        var outer = TestSpan.Create($"id =>\n        parents.Any({inner})");
        var source = Prelude + $$"""
                static bool M(int[] ids, int[] parents) => ids.Any({{outer}});
            }
            """;

        await FixNestedPair(source, outer, inner);
    }

    [Theory]
    [InlineData("ids.Any(id => parents.Any(parent => ids.Any(child => child == parent)))")]
    [InlineData("ids.All(id => parents.All(parent => ids.All(child => child == parent)))")]
    [InlineData("ids.Where((id, index) => parents.Where(parent => ids.Any(child => child == parent)).Any()).Any()")]
    [InlineData("Enumerable.Any(ids, predicate: (int id) => Enumerable.Any(parents, parent => ids.Any(child => child == parent)))")]
    public async Task ThirdCompactLevelReportsOuterLambdaAndRetainsExactDecision(string query)
    {
        var test = Fixes.CompoundPredicates()
            .WithSource(Prelude + "static bool M(int[] ids, int[] parents) => " + query + ";}")
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, span: null, CompoundPredicateCodeFixProvider.BlockKey);

        var original = await test.RunAsync();
        var diagnostic = Assert.Single(original.Diagnostics);
        var root = (await original.Document.GetSyntaxRootAsync())!;
        var lambda = root.DescendantNodes().OfType<LambdaExpressionSyntax>().First();
        Assert.Equal(lambda.Span, diagnostic.Location.SourceSpan);
        var expression = Assert.IsAssignableFrom<ExpressionSyntax>(lambda.Body);

        var outcome = await test
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var block = Assert.IsType<BlockSyntax>((await outcome.Document.GetSyntaxRootAsync())!.DescendantNodes()
            .OfType<LambdaExpressionSyntax>().First().Body);
        var decision = Assert.IsType<IfStatementSyntax>(block.Statements[0]);
        Assert.Equal(expression.WithoutTrivia().ToString(), decision.Condition.ToString());
        Assert.Equal("return true;", Assert.Single(Assert.IsType<BlockSyntax>(decision.Statement).Statements).ToString());
        Assert.Equal("return false;", block.Statements[1].ToString());
    }

    [Fact]
    public async Task DeeperChainReportsOneDepthDiagnosticPerPass()
    {
        var outer = TestSpan.Create("a => ids.Any(b => ids.Any(c => ids.Any(d => d == a)))");

        await Fixes.CompoundPredicates()
            .WithSource(Prelude + $"static bool M(int[] ids) => ids.Any({outer}); }}")
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, outer)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, outer, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(outer)
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, span: null, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("ids.Any(a => ids.Any(b => { return ids.Any(c => ids.Any(d => d == c)); }))")]
    [InlineData("ids.Any(a => ids.Any(b => Match(ids, b)))")]
    [InlineData("ids.Any(a => ids.Any(b => Fake.Any(ids, c => ids.Any(d => d == c))))")]
    [InlineData("ids.Where(a => ids.Any(b => b == a)).Any(a => ids.All(b => b == a))")]
    public async Task BlocksNamedStagesAndUncataloguedLambdasBreakCompactDepth(string query)
    {
        var source = Prelude + "static bool M(int[] ids) => " + query + ";"
            + "static bool Match(int[] ids, int value) => ids.Any(c => ids.Any(d => d == value));}"
            + "static class Fake { public static bool Any(int[] source, System.Func<int, bool> predicate) => true; }";
        await ExpectAccepted(source);
    }

    [Fact]
    public async Task ReviewedConjunctionProducesFlatGuardsAndExplicitOutcomes()
    {
        var predicate = TestSpan.Create("id => IsLab(id) && id > 0 && parents.Any(parent => parent == id)");

        var outcome = await Fixes.CompoundPredicates()
            .WithSource(Prelude + $"static bool M(int[] ids, int[] parents) => ids.Any({predicate}); }}")
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, predicate, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(predicate)
            .ExpectCompiles()
            .RunAsync();

        var lambda = (await outcome.Document.GetSyntaxRootAsync())!.DescendantNodes().OfType<LambdaExpressionSyntax>().First();
        var block = Assert.IsType<BlockSyntax>(lambda.Body);
        Assert.Equal(4, block.Statements.Count);
        foreach (var guard in block.Statements.OfType<IfStatementSyntax>())
        {
            var exit = Assert.Single(Assert.IsType<BlockSyntax>(guard.Statement).Statements);
            Assert.Equal("return false;", exit.ToString());
        }

        Assert.Equal("return true;", block.Statements.Last().ToString());
    }

    [Theory]
    [InlineData("Fake.Any(ids, id => IsLab(id) && parents.Any(parent => parent == id))")]
    [InlineData("ids.Any(id => IsLab(id) && Fake.Any(parents, parent => parent == id))")]
    public async Task UserMethodsWithFrameworkNamesAreAccepted(string query)
    {
        var source = Prelude + "static bool M(int[] ids, int[] parents) => " + query + ";}"
            + "static class Fake { public static bool Any(int[] source, System.Func<int, bool> predicate) => true; }";
        await ExpectAccepted(source);
    }

    [Fact]
    public async Task SourceDefinedEnumerableIsNotFrameworkMetadata()
    {
        await ExpectAccepted("""
            using System;
            using System.Linq;
            namespace System.Linq
            {
                public static class Enumerable
                {
                    public static bool Any<T>(this T[] source, Func<T, bool> predicate) => true;
                }
            }
            class C
            {
                static bool M(int[] ids, int[] parents) => ids.Any(id => id > 0 && parents.Any(parent => parent == id));
            }
            """);
    }

    [Fact]
    public async Task OriginalRegistryShapeIsReported()
    {
        var inner = TestSpan.Create("""
            group => group.Parents.Any(parent => parent == id)
                            && group.Lessons.Where(lesson => lesson.Id == id).Any(lesson => lesson.IsLab)
            """);
        var outer = TestSpan.Create($$"""
            id => IsLab(id)
                    && groups.Any({{inner}})
            """);
        var source = $$"""
            using System.Linq;
            class C
            {
                sealed record Lesson(int Id, bool IsLab);
                sealed record Group(int[] Parents, Lesson[] Lessons);
                static bool M(int[] ids, Group[] groups) => ids.Any({{outer}});
                static bool IsLab(int id) => id > 0;
            }
            """;

        await FixNestedPair(source, outer, inner);
    }

    [Fact]
    public async Task NullablePatternFlowSurvivesSavedSource()
    {
        var predicate = TestSpan.Create("value => value is not null && lengths.Any(length => length == value.Length)");

        await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static bool M(string?[] values, int[] lengths) => values.Any({{predicate}});
                }
                """)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, predicate, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(predicate)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task PragmaAndGeneratedCodeAreRespected()
    {
        var body = Prelude + "static bool M(int[] ids) => ids.Any(id => IsLab(id) && ids.Any(p => p == id));}";
        await ExpectAccepted("#pragma warning disable CR0403\n" + body);
        await ExpectAccepted("// <auto-generated/>\n" + body);
    }

    private static async Task ExpectAccepted(string source)
    {
        await Analyzers.For<CompoundPredicateAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectCompiles()
            .RunAsync();
    }

    private static async Task FixNestedPair(string source, TestSpan outer, TestSpan inner)
    {
        await Fixes.CompoundPredicates()
            .WithSource(source)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, outer)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, inner)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, outer, CompoundPredicateCodeFixProvider.BlockKey)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, inner, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(outer)
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, span: null, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }
}
