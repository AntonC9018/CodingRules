using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedAliasExpansionTests
{
    [Fact]
    public async Task ReadOnlyCapturedClosureKeepsUnchangedArgumentsAsOriginalIdentifiers()
    {
        var argument = TestSpan.Create("int.Parse(\"7\".Trim())");
        var outcome = await ExpandSingle(
            $$"""
            using System;
            class C
            {
                static string Use(string reporter, string course, string[] groups, Action inspect, int value)
                {
                    inspect();
                    return $"{reporter}:{course}:{groups[0]}:{value}";
                }
                public static string Run()
                {
                    string reporter = "reporter";
                    string course = "course";
                    string[] groups = ["group"];
                    Action inspect = () => { _ = reporter; _ = course; _ = groups; };
                    return Use(reporter, course, groups, inspect, {{argument}});
                }
            }
            """,
            argument);

        Assert.Contains("Use(reporter, course, groups, inspect,", outcome.Text);
    }

    [Fact]
    public async Task ExpansionSnapshotsLocalWrittenByCallableBetweenArguments()
    {
        var argument = TestSpan.Create("Mutate(int.Parse(\"1\"))");
        var outcome = await ExpandSingle(
            $$"""
            class C
            {
                static string Use(string first, string second) => first + ":" + second;
                public static string Run()
                {
                    string value = "before";
                    string Mutate(int valueToIgnore) { value = "after"; return value; }
                    return Use(value, {{argument}});
                }
            }
            """,
            argument);

        Assert.Equal("before:after", outcome.OriginalOutput);
    }

    [Fact]
    public async Task ExpansionSnapshotsStructValueWrittenByCallableBetweenArguments()
    {
        var argument = TestSpan.Create("Mutate(int.Parse(\"1\"))");
        var outcome = await ExpandSingle(
            $$"""
            struct Counter
            {
                public int Value;
                public Counter(int value) => Value = value;
                public int Read(int delta) { Value += delta; return Value; }
            }
            class C
            {
                static string Use(Counter first, int delta) => first.Value + ":" + delta;
                public static string Run()
                {
                    var counter = new Counter(10);
                    int Mutate(int valueToIgnore) { counter.Value = 50; return 2; }
                    var result = Use(counter, {{argument}});
                    return result + ":" + counter.Value;
                }
            }
            """,
            argument);

        Assert.Equal("10:2:50", outcome.OriginalOutput);
    }

    private static async Task<TestOutcome> ExpandSingle(string source, TestSpan argument)
    {
        return await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, argument)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(argument)
            .ExpectSameOutput()
            .RunAsync();
    }
}
