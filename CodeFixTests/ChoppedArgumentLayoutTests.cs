using Microsoft.CodeAnalysis.Formatting;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed partial class FormattingReuseTests
{
    [Fact]
    public async Task ChoppedInvocationAndConstructorArgumentsMoveTheFirstArgument()
    {
        const string source = """
            class Value { public Value(int first, int second) { } }
            class C
            {
                void Use(int first, int second) { }
                void Use(Value value) { }
                void Run()
                {
                    Use(1,
                        2);
                    _ = new Value(1,
                        2);
                    Value implicitValue = new(1,
                        2);
                    Use(first: 1,
                        second: 2);
                }
            }
            """;

        var outcome = await FormattingFixes()
            .WithSource(source)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, 4)
            .Fix(InitializerCallLayoutAnalyzer.ChoppedArgumentRule).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var changed = await Formatter.FormatAsync(outcome.Document);
        var text = (await changed.GetTextAsync()).ToString();
        Assert.True(text.Contains("Use(\n            1,\n            2);"), text);
        Assert.Contains("new Value(\n            1,\n            2);", text);
        Assert.Contains("new(\n            1,\n            2);", text);
        Assert.Contains("Use(\n            first: 1,\n            second: 2);", text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task LambdaAndSoleConstructedInvocationKeepTheirExistingExceptions()
    {
        const string source = """
            using System;
            class Value { public Value(int first, int second) { } }
            class C
            {
                void Use(Func<int, int> transform, int value) { }
                void Use(Value value) { }
                void Run()
                {
                    Use(value =>
                    {
                        return value;
                    },
                    2);
                    Use(
                        new(
                            1,
                            2));
                }
            }
            """;

        var outcome = await FormattingFixes()
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ArgumentRule)
            .Fix(InitializerCallLayoutAnalyzer.ArgumentRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var changed = await Formatter.FormatAsync(outcome.Document);
        var text = (await changed.GetTextAsync()).ToString();
        Assert.Contains("Use(new(", text);
        Assert.Contains("value =>", text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task ChoppedArgumentsPreserveCommentsAndMultilineStringTokens()
    {
        const string source = """"
            class C
            {
                void Use(string first, string second, int third) { }
                void Run()
                {
                    Use("first", /* keep this */
                        """
                        line one
                        line two
                        """,
                        3);
                    Use(/* keep beside opener */ "first",
                        "second",
                        3);
                }
            }
            """";

        var outcome = await FormattingFixes()
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ChoppedArgumentRule)
            .Fix(InitializerCallLayoutAnalyzer.ChoppedArgumentRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var changed = await Formatter.FormatAsync(outcome.Document);
        var text = (await changed.GetTextAsync()).ToString();
        Assert.True(text.Contains("Use(\n            \"first\", /* keep this */"), text);
        Assert.Contains("line one", text);
        Assert.Contains("line two", text);
        Assert.Contains("/* keep beside opener */", text);
        Assert.Contains("Use(/* keep beside opener */ \"first\",\n", text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task MultilineArgumentContentAloneDoesNotChopTheList()
    {
        await FormattingAnalyzers()
            .WithSource(""""
                class C
                {
                    void Use(string text, int count) { }
                    void Run()
                    {
                        Use("""
                            first line
                            second line
                            """, 2);
                    }
                }
                """")
            .RunAsync();
    }

    [Fact]
    public async Task DirectivesAndCallerSensitiveChopsDoNotOfferFixes()
    {
        await FormattingAnalyzers()
            .WithSource("""
                class C
                {
                    void Use(int first, int second, int third) { }
                    void Run()
                    {
                        Use(1,
                #if true
                            2,
                #else
                            3,
                #endif
                            4);
                    }
                }
                """)
            .RunAsync();

        var captured = TestSpan.Create("(");
        var line = TestSpan.Create("(");
        await FormattingFixes()
            .WithSource($$"""
                using System.Runtime.CompilerServices;
                class C
                {
                    static int Line([CallerLineNumber] int line = 0) { return line; }
                    static string Capture(int value, [CallerArgumentExpression("value")] string expression = "") => expression;
                    static int Use(int first, int second) { return first + second; }
                    static string Run()
                    {
                        var captured = Capture(Use{{captured}}1,
                            2));
                        var line = Use{{line}}Line(),
                            2);
                        return captured + line;
                    }
                }
                """)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, captured)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, line)
            .ExpectFixes(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, captured)
            .ExpectFixes(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, line)
            .RunAsync();
    }
}
