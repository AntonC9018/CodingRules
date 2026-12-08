using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedPolicyTests
{
    [Theory]
    [InlineData("record C(int State) { C M(C frame) => frame with { State = 1 }; }", 0)]
    [InlineData("record C(int State) { C M(C frame) => frame with { State = 1 + 2 + 3 }; }", 0)]
    [InlineData("record C(int State) { static int Use(int x) => x; C M(C frame) => frame with { State = Use(Use(Use(1))) }; }", 1)]
    [InlineData("class C { object Get(int x) => x; string M() { var value = (string)Get(1); return value; } }", 0)]
    [InlineData("class C { object Get(int x) => x; string M() { var value = (string)Get(1 + 2 + 3); return value; } }", 0)]
    [InlineData("class C { static int Use(int x) => x; object Get(int x) => x; string M() { var value = (string)Get(Use(Use(1))); return value; } }", 1)]
    public async Task RecordUpdatesAndLookupCastsRetainInnerOperationChecks(string source, int expectedCount)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnosticCount(StatementOperationAnalyzer.NestedRule, expectedCount)
            .RunAsync();
    }

    [Fact]
    public async Task OrdinaryComputationPrefersLocalAndSimplifiesTypes()
    {
        var argument = TestSpan.Create("Create(Create(4).Capacity)");
        var outcome = await Fixes.StatementOperations()
            .WithSource($$"""
                using System.Text;
                class C
                {
                    static string Use(StringBuilder value) => value.Capacity.ToString();
                    static StringBuilder Create(int capacity) => new(capacity);
                    public static string Run() => Use({{argument}});
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, argument)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                argument,
                StatementOperationCodeFixProvider.ExpandKey,
                StatementOperationCodeFixProvider.ExtractKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(argument)
            .ExpectSameOutput()
            .RunAsync();

        Assert.DoesNotContain("global::", outcome.Text);
        Assert.DoesNotContain("Calculate", outcome.Text);
    }

    [Fact]
    public async Task ConditionalHelperUsesReturnsInsteadOfStagingTheDecision()
    {
        var conditional = TestSpan.Create("month >= 8 ? year : year - 1");
        var outcome = await Fixes.StatementOperations()
            .WithSource($$"""
                class C
                {
                    static int Use(int value) => value;
                    static int M(int month, int year) => Use({{conditional}});
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.ConditionalRule, conditional)
            .Fix(StatementOperationAnalyzer.ConditionalRule, StatementOperationCodeFixProvider.ExtractKey).On(conditional)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("return year;", outcome.Text);
        Assert.Contains("return year - 1;", outcome.Text);
    }

    [Fact]
    public async Task SimplifiedTypeStillDisambiguatesAConflictingShortName()
    {
        var argument = TestSpan.Create("Create(Create(4).Capacity)");
        var outcome = await Fixes.StatementOperations()
            .WithSource($$"""
                class StringBuilder { }
                class C
                {
                    static string Use(System.Text.StringBuilder value) => value.Capacity.ToString();
                    static System.Text.StringBuilder Create(int capacity) => new(capacity);
                    public static string Run() => Use({{argument}});
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, argument)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(argument)
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("System.Text.StringBuilder", outcome.Text);
        Assert.DoesNotContain("global::", outcome.Text);
    }

    [Theory]
    [InlineData("bool value; if (flag) { value = true; } else { value = false; } return value;", 1)]
    [InlineData("bool value; if (flag) { value = true; } else { if (flag) { value = false; } else { value = flag; } } return value;", 1)]
    [InlineData("bool value = false; if (flag) { value = true; } return value;", 0)]
    [InlineData("bool value; if (flag) { value = true; } else { return false; } return value;", 0)]
    public async Task BranchingBooleanValuesHaveTheirOwnManualFinding(string body, int count)
    {
        await Analyzers.For<DecisionValueAnalyzer>(Projects.Preview)
            .WithSource("class C { bool M(bool flag) { " + body + " } }")
            .ExpectDiagnosticCount(DecisionValueAnalyzer.Rule, count)
            .RunAsync();
    }

    [Fact]
    public async Task WhitespaceAndAssessmentChecksRequireControlFlow()
    {
        var condition = TestSpan.Create("!string.IsNullOrWhiteSpace(text) && !IsAssessment(text)");

        await Analyzers.For<InlineConditionAnalyzer>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    static bool IsAssessment(string text) => text.Length > 2;
                    bool M(string text) => {{condition}};
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .RunAsync();
    }

    [Fact]
    public async Task StableParameterIsReusedButCapturedParameterIsFrozen()
    {
        var stableArgument = TestSpan.Create("Get(Get(1))");
        var stableOutcome = await Fixes.StatementOperations()
            .WithSource($$"""
                class C
                {
                    static int Get(int value) => value + 1;
                    static string Use(string text, int value) => text + value;
                    public static string Run()
                    {
                        string text = "before";
                        return Use(text, {{stableArgument}});
                    }
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, stableArgument)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(stableArgument)
            .ExpectSameOutput()
            .RunAsync();

        Assert.DoesNotContain("text2 = text", stableOutcome.Text);

        var capturedArgument = TestSpan.Create("Get(Get(1))");
        await Fixes.StatementOperations()
            .WithSource($$"""
                class C
                {
                    static string Use(string text, int value) => text + value;
                    public static string Run()
                    {
                        string text = "before";
                        int Get(int value) { text = "after"; return value; }
                        return Use(text, {{capturedArgument}});
                    }
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, capturedArgument)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(capturedArgument)
            .ExpectOutput("before1")
            .RunAsync();
    }

    [Fact]
    public async Task ComparerRepresentationOverloadsAreAllowedWithoutExemptingOtherEqualsMethods()
    {
        var first = TestSpan.Create("Equals");
        var second = TestSpan.Create("Equals");

        await Analyzers.For<OverloadConfigurationAnalyzer>(Projects.Preview)
            .WithSource($$"""
                using System;
                using System.Collections.Generic;
                class C : IEqualityComparer<string>
                {
                    public bool Equals(string? x, string? y) => x == y;
                    public bool Equals(ReadOnlySpan<char> x, ReadOnlySpan<char> y) => x.SequenceEqual(y);
                    public int GetHashCode(string value) => value.GetHashCode();
                }
                class D
                {
                    public bool {{first}}(int left, int right) => left == right;
                    public bool {{second}}(int left, string right) => false;
                }
                """)
            .ExpectDiagnostic(OverloadConfigurationAnalyzer.Rule, first)
            .ExpectDiagnostic(OverloadConfigurationAnalyzer.Rule, second)
            .RunAsync();
    }

    [Fact]
    public async Task SingleMemberRecordUpdatesHaveNewlinesAndTrailingComma()
    {
        var brace = TestSpan.Create("{");
        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource($"record C(int State) {{ C M(C frame) => frame with {brace} State = 1 }}; }}")
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule, brace)
            .ExpectFixes(
                InitializerCallLayoutAnalyzer.InitializerRule,
                brace,
                nameof(InitializerCallLayoutCodeFixProvider))
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule, nameof(InitializerCallLayoutCodeFixProvider)).On(brace)
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains("with\n", outcome.Text);
        Assert.Contains("State = 1,", outcome.Text);
    }
}
