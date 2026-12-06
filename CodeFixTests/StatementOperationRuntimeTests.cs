using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class StatementOperationRuntimeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ReceiverAndEarlierConversionPrecedeTheSelectedProducer(bool receiverThrows, bool conversionThrows)
    {
        var nested = TestSpan.Create("Produce(2)");
        var source = $$"""
            using System;
            using System.Collections.Generic;
            public class C
            {
                static readonly List<string> Events = new();
                class Input
                {
                    public static implicit operator int(Input value)
                    {
                        Events.Add("convert");
                        if ({{conversionThrows.ToString().ToLowerInvariant()}}) throw new Exception();
                        return 1;
                    }
                }
                static C Receiver()
                {
                    Events.Add("receiver");
                    if ({{receiverThrows.ToString().ToLowerInvariant()}}) throw new Exception();
                    return new C();
                }
                static int Produce(int value) { Events.Add("produce"); return value; }
                static int Later() { Events.Add("later"); return 3; }
                void Use(int first, int second, int third) { Events.Add("use"); }
                public static string Run()
                {
                    Events.Clear();
                    try { Receiver().Use(new Input(), {{nested}}, Later()); }
                    catch { Events.Add("throw"); }
                    return string.Join(",", Events);
                }
            }
            """;
        var expected = receiverThrows
            ? "receiver,throw"
            : conversionThrows
                ? "receiver,convert,throw"
                : "receiver,convert,produce,later,use";

        await AssertRuntime(source, expected, nested);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LazyAndConditionalArmsEvaluateOnlyWhenReached(bool flag)
    {
        var nested = TestSpan.Create("Get(Get(1))");
        var source = $$"""
            using System.Collections.Generic;
            public class C
            {
                static List<string> Events = new();
                static int Get(int value) { Events.Add("get" + value); return value; }
                static int Use(int value) { Events.Add("use" + value); return value; }
                public static string Run()
                {
                    Events.Clear();
                    bool flag = {{flag.ToString().ToLowerInvariant()}};
                    int result = flag ? Use({{nested}}) : 0;
                    return result + ":" + string.Join(",", Events);
                }
            }
            """;

        await AssertRuntime(source, flag ? "1:get1,get1,use1" : "0:", nested);
    }

    [Theory]
    [InlineData("Target().Value = Use(Get(Get(2)));", "receiver,get2,get2,use2,set2")]
    [InlineData("Target().array[Index()] = Use(Get(Get(2)));", "receiver,index,get2,get2,use2")]
    public async Task AssignmentLocationsAreEvaluatedBeforeTheRhs(string statement, string expected)
    {
        var nested = TestSpan.Create("Get(Get(2))");
        var source = $$"""
            using System.Collections.Generic;
            public class C
            {
                static List<string> Events = new();
                public int[] array = new int[1];
                public int Value { set { Events.Add("set" + value); } }
                static C Target() { Events.Add("receiver"); return new C(); }
                static int Index() { Events.Add("index"); return 0; }
                static int Get(int value) { Events.Add("get" + value); return value; }
                static int Use(int value) { Events.Add("use" + value); return value; }
                public static string Run()
                {
                    Events.Clear();
                    {{statement.Mark(nested)}}
                    return string.Join(",", Events);
                }
            }
            """;

        await AssertRuntime(source, expected, nested);
    }

    [Fact]
    public async Task EarlierValuesAreSnapshotsEvenWhenTheProducerChangesThem()
    {
        var nested = TestSpan.Create("Change(Change(2))");
        var source = $$"""
            public class C
            {
                static int current;
                static int Change(int value) { current = value; return value; }
                static int Use(int first, int second, int third)
                {
                    int firstPart = first * 100;
                    int secondPart = second * 10;
                    int combined = firstPart + secondPart;
                    return combined + third;
                }
                public static string Run()
                {
                    current = 1;
                    int result = Use(current, {{nested}}, current);
                    return result.ToString();
                }
            }
            """;

        await AssertRuntime(source, "122", nested);
    }

    [Fact]
    public async Task ArithmeticGroupingRemainsIntactWithoutAFix()
    {
        const string source = """
            public class C
            {
                static int Use(int value) => value;
                public static string Run()
                {
                    int a = 1, b = 2, c = 3;
                    int result = Use((a + b) * c);
                    return result.ToString();
                }
            }
            """;

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectOutput("9")
            .RunAsync();
    }

    private static async Task AssertRuntime(string source, string expected, TestSpan span)
    {
        var test = Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, span)
            .ExpectOutput(expected)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                span,
                StatementOperationCodeFixProvider.ExpandKey,
                StatementOperationCodeFixProvider.ExtractKey);

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
