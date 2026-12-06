using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedCompoundArgumentTests
{
    [Theory]
    [InlineData("Make()")]
    [InlineData("Current")]
    [InlineData("new Counter(10)")]
    public async Task StructTemporaryRetainsReceiverAndArgumentEvaluationOrder(string receiver)
    {
        var operation = TestSpan.Create($"{receiver}.Read(Input(2))");
        var source = $$"""
            struct Counter(int value)
            {
                public int Read(int delta) { value += delta; return value; }
            }
            class C
            {
                static string trace = "";
                static Counter Make() { trace += "receiver;"; return new(10); }
                static Counter Current { get { trace += "property;"; return new(10); } }
                static int Input(int value) { trace += "argument;"; return value; }
                static int Use(int value) => value;
                public static string Run()
                {
                    trace = "";
                    var result = Use({{operation}});
                    return result + ":" + trace;
                }
            }
            """;

        string[] keys =
        [
            StatementOperationCodeFixProvider.ExpandKey,
            StatementOperationCodeFixProvider.ExtractKey,
        ];
        var test = Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, operation)
            .ExpectFixes(StatementOperationAnalyzer.NestedRule, operation, keys);

        foreach (var key in keys)
        {
            await test
                .Fix(StatementOperationAnalyzer.NestedRule, key).On(operation)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();
        }
    }

    [Theory]
    [InlineData("local")]
    [InlineData("stored")]
    [InlineData("GetReference()")]
    [InlineData("GetReadOnlyReference()")]
    public async Task AliasedStructReceiversKeepTheirStorageDuringArgumentMutation(string receiver)
    {
        var argument = TestSpan.Create("Mutate(Mutate(2))");
        var source = $$"""
            struct Counter(int value)
            {
                public int Value = value;
                public int Read(int delta) { Value += delta; return Value; }
            }
            class C
            {
                static Counter stored;
                static ref Counter GetReference() => ref stored;
                static ref readonly Counter GetReadOnlyReference() => ref stored;
                static int Use(int value) => value;
                public static string Run()
                {
                    stored = new(10);
                    var local = new Counter(10);
                    int Mutate(int delta)
                    {
                        stored.Value = 50;
                        local.Value = 50;
                        return delta;
                    }
                    var result = Use({{receiver}}.Read({{argument}}));
                    return result + ":" + stored.Value + ":" + local.Value;
                }
            }
            """;

        string[] passTwoKeys = receiver == "local"
            ? [StatementOperationCodeFixProvider.ExpandKey]
            : [StatementOperationCodeFixProvider.ExpandKey, StatementOperationCodeFixProvider.ExtractKey];
        var extracted = Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, argument)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                argument,
                StatementOperationCodeFixProvider.ExtractKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(argument)
            .ExpectCompiles()
            .ExpectSameOutput()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule)
            .ExpectFixes(StatementOperationAnalyzer.NestedRule, span: null, passTwoKeys);

        foreach (var key in passTwoKeys)
        {
            await extracted
                .Fix(StatementOperationAnalyzer.NestedRule, key).OnSingle()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();
        }
    }

    [Theory]
    [InlineData(false, "done:0")]
    [InlineData(true, "missing:1")]
    public async Task ConditionalAssertionKeepsLookupInsideTheConditionalCall(bool debug, string expected)
    {
        var comparison = TestSpan.Create("""ReadRoot().GetProperty("fileCount").GetInt32() >= 1""");
        var source = (debug ? "#define DEBUG\n" : "") + $$"""
            using System.Collections.Generic;
            using System.Diagnostics;
            using System.Text.Json;
            class C
            {
                public static string Run()
                {
                    using var data = JsonDocument.Parse("{}");
                    var reads = 0;
                    JsonElement ReadRoot() { reads++; return data.RootElement; }
                    try
                    {
                        Debug.Assert({{comparison}}, "message");
                        return "done:" + reads;
                    }
                    catch (KeyNotFoundException)
                    {
                        return "missing:" + reads;
                    }
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectOutput(expected)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, comparison)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                comparison,
                StatementOperationCodeFixProvider.ExtractKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(comparison)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectOutput(expected)
            .RunAsync();
    }

    [Fact]
    public async Task JsonLookupComparisonHasNamedStepsAndPreservesItsResult()
    {
        var comparison = TestSpan.Create("""data.RootElement.GetProperty("fileCount").GetInt32() >= 1""");
        var source = $$"""
            using System.Text.Json;
            class C
            {
                static string Check(bool value) => value.ToString();
                public static string Run()
                {
                    using var data = JsonDocument.Parse("{\"fileCount\":2}");
                    return Check({{comparison}});
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, comparison)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                comparison,
                StatementOperationCodeFixProvider.ExpandKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(comparison)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
