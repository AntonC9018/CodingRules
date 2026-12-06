using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

/// <summary>
/// Expression trees are translated by a provider and must stay inline, so the
/// statement-operation, condition, chain-lambda and UTF-8 rules ignore them.
/// The same bodies as delegates prove that each rule would otherwise report.
/// </summary>
public sealed class ExpressionTreeExclusionTests
{
    [Fact]
    public async Task DelegateBodiesAreReported()
    {
        var condition = TestSpan.Create("item.A > 0 && item.B > 0 || item.C > 0 && item.A < 9");
        var firstNested = TestSpan.Create("Get(Get(item.A))");
        var chain = TestSpan.Create("row => row.Select(cell => cell.ToString())");
        var bytes = TestSpan.Create("""Encoding.UTF8.GetBytes("abc")""");
        var secondNested = TestSpan.Create("Get(Get(item.B))");
        var source = Source(tree: false)
            .Mark(condition)
            .Mark(firstNested)
            .Mark(chain)
            .Mark(bytes)
            .Mark(secondNested);

        await Analyze(source)
            .ExpectDiagnostic(InlineConditionAnalyzer.MixedRule, condition)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, firstNested)
            .ExpectDiagnostic(NestedChainLambdaAnalyzer.Rule, chain)
            .ExpectDiagnostic(Utf8LiteralAnalyzer.Rule, bytes)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, secondNested)
            .RunAsync();
    }

    [Fact]
    public async Task ExpressionTreeLambdasAndQueriesAreIgnored()
    {
        await Analyze(Source(tree: true)).RunAsync();
    }

    private static AnalyzerTestBuilder<StatementOperationAnalyzer, DefaultVerifier> Analyze(string source)
    {
        return Analyzers.For<StatementOperationAnalyzer>(Projects.CSharp12)
            .WithAdditionalAnalyzers(
                new InlineConditionAnalyzer(),
                new NestedChainLambdaAnalyzer(),
                new Utf8LiteralAnalyzer())
            .WithSource(source);
    }

    private static string Source(bool tree)
    {
        string Wrap(string type) => tree ? $"Expression<{type}>" : type;
        var query = tree ? "items" : "items.AsEnumerable()";
        return $$"""
            using System;
            using System.Linq;
            using System.Linq.Expressions;
            using System.Text;
            class Item { public byte[] Bytes = new byte[0]; public int A; public int B; public int C; }
            static class C
            {
                static int Get(int value) => value;
                static int Use(int value) => value;
                static object M(IQueryable<Item> items)
                {
                    {{Wrap("Func<Item, bool>")}} condition = item => item.A > 0 && item.B > 0 || item.C > 0 && item.A < 9;
                    {{Wrap("Func<Item, int>")}} nested = item => Use(Get(Get(item.A)));
                    {{Wrap("Func<int[][], object>")}} chain = rows => rows.Select(row => row.Select(cell => cell.ToString()));
                    {{Wrap("Func<int>")}} bytes = () => Encoding.UTF8.GetBytes("abc").Length;
                    var selected = from item in {{query}} select Use(Get(Get(item.B)));
                    return new object[] { condition, nested, chain, bytes, selected };
                }
            }
            """;
    }
}
