using Xunit;

namespace CodingRules;

public sealed class ConstructionArgumentTests
{
    [Theory]
    [InlineData("Use(new Item(1, [2, 3]))")]
    [InlineData("Use(new Item(1 + 2, [3]))")]
    [InlineData("UseMany(new Item(1, [2, 3]))")]
    [InlineData("Use(item: new(1, [2, 3]))")]
    [InlineData("Use(item: new Item(1, [2, 3]), extra: 4)")]
    [InlineData("Use(item: new(1, [2, 3]), extra: 4)")]
    [InlineData("Use(new Item(1, [2]), new Item(2, [3]))")]
    [InlineData("UseMany(new Item(1, [2]), new Item(2, [3]))")]
    [InlineData("Use(first: new(1, [2]), second: new(2, [3]))")]
    [InlineData("Use(new Item(1, [2]), Get(3))")]
    public async Task DirectConstructionArgumentsAllowSimpleAndCollectionInputs(string expression)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(Source(expression))
            .RunAsync();
    }

    [Theory]
    [InlineData("Use(new Item(Get(1), [2]), new Item(2, [3]))", "CR0300", true)]
    [InlineData("UseMany(new Item(Get(1), [2]), new Item(Get(2), [3]))", "CR0300,CR0300", false)]
    [InlineData("Use(first: new(Get(1), [2]), second: new(Get(2), [3]))", "CR0300,CR0300", true)]
    [InlineData("Use(new Pair(new Item(1, [2]), new Item(2, [3])))", "CR0300", true)]
    [InlineData("Use(new Item(Get(1), [2]))", "CR0300", true)]
    [InlineData("Use(new Item(flag ? 1 : 2, [3]))", "CR0301", true)]
    [InlineData("Use(new Item(1, [2]), Get(Get(3)))", "CR0300", true)]
    public async Task RemainingComputationsHaveBehaviorPreservingSavedFixes(string expression, string expectedIds, bool canExpand)
    {
        var expected = expectedIds.Split(',');
        var rule = expected[0] == StatementOperationAnalyzer.ConditionalRule.Id
            ? StatementOperationAnalyzer.ConditionalRule
            : StatementOperationAnalyzer.NestedRule;
        var test = Fixes.StatementOperations()
            .WithSource(Source(expression))
            .ExpectDiagnosticCount(rule, expected.Length);

        var keys = canExpand
            ? new[] { StatementOperationCodeFixProvider.ExtractKey, StatementOperationCodeFixProvider.ExpandKey }
            : new[] { StatementOperationCodeFixProvider.ExtractKey };

        foreach (var key in keys)
        {
            await test
                .Fix(rule, key).OnEach()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();
        }
    }

    private static string Source(string expression)
    {
        return $$"""
            record Item(int Value, int[] Values);
            record Pair(Item Left, Item Right);
            class C
            {
                static int calls;
                static bool flag = true;
                static int Get(int value) { calls++; return value; }
                static string Use(Item item, int extra = 0) => $"{item.Value}:{item.Values.Length}:{extra}:{calls}";
                static string Use(Item first, Item second) => $"{first.Value}:{second.Value}:{calls}";
                static string Use(Pair pair) => $"{pair.Left.Value}:{pair.Right.Value}:{calls}";
                static string UseMany(params Item[] items) => items.Length.ToString();
                public static string Run()
                {
                    calls = 0;
                    return {{expression}};
                }
            }
            """;
    }
}
