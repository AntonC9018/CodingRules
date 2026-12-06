using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NestedChainLambdaAnalyzerTests
{
    [Theory]
    [InlineData("rows.Select(row => row.Where(cell => cell > 0).Count())", "row => row.Where(cell => cell > 0).Count()")]
    [InlineData("rows.Select(row => Apply(row, cell => cell + 1))", "row => Apply(row, cell => cell + 1)")]
    [InlineData("rows.Where(row => row.Length > 0).Select(row => row.Select(cell => cell.ToString()))", "row => row.Select(cell => cell.ToString())")]
    [InlineData("rows.Select(row => rows.Select(other => other.Select(cell => cell)))", "row => rows.Select(other => other.Select(cell => cell))")]
    public async Task ChainLambdaWithAnotherLambdaInItsExpressionBodyIsReported(string expression, string reported)
    {
        var lambda = TestSpan.Create(reported);

        await Analyzers.For<NestedChainLambdaAnalyzer>()
            .WithSource(Source(expression).Mark(lambda))
            .ExpectDiagnostic(NestedChainLambdaAnalyzer.Rule, lambda)
            .RunAsync();
    }

    [Theory]
    [InlineData("rows.Where(row => row.Length > 0).Select(row => row.Length).ToList()")]
    [InlineData("rows.Select(row => { var positive = row.Where(cell => cell > 0); return positive.Count(); })")]
    [InlineData("rows.Any(row => row.Any(cell => cell > 0))")]
    [InlineData("Apply(rows, row => row.Select(cell => cell).ToArray())")]
    [InlineData("rows.Select(row => Count(row))")]
    [InlineData("rows.Select<int[], Func<int, int>>(row => cell => cell + row.Length)")]
    [InlineData("rows.Select<int[], Func<int, int>>(row => (cell => cell + row.Length))")]
    public async Task FlatChainsBlocksPredicateNestingAndPlainCallsAreAccepted(string expression)
    {
        await Analyzers.For<NestedChainLambdaAnalyzer>()
            .WithSource(Source(expression))
            .RunAsync();
    }

    private static string Source(string expression)
    {
        return """
            using System;
            using System.Linq;
            static class C
            {
                static T Apply<T>(T value, Func<T, T> change) => value;
                static int[] Apply(int[] value, Func<int, int> change) => value;
                static int Count(int[] row) => row.Length;
                static object M(int[][] rows) => EXPRESSION;
            }
            """.Replace("EXPRESSION", expression);
    }
}
