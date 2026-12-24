using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Roslynator.CSharp.Analysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

/// <summary>Fixes write the line ending of the edited file, or the configured one.</summary>
public sealed class LineEndingTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task RequiredBraces(string lineBreak)
    {
        await KeepsLineEnding<BracesAndCastSpacingAnalyzer, BracesAndCastSpacingCodeFixProvider>(
            BracesAndCastSpacingAnalyzer.BracesRule.Id,
            lineBreak,
            """
            class C
            {
                static int M(bool flag)
                {
                    if (flag)
                        return 1;
                    return 2;
                }
            }
            """,
            """
            class C
            {
                static int M(bool flag)
                {
                    if (flag)
                    {
                        return 1;
                    }
                    return 2;
                }
            }
            """);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task SwitchSectionBraces(string lineBreak)
    {
        await KeepsLineEnding<SwitchSectionBracesAnalyzer, SwitchSectionBracesCodeFixProvider>(
            SwitchSectionBracesAnalyzer.Rule.Id,
            lineBreak,
            """
            class C
            {
                static int M(int kind)
                {
                    switch (kind)
                    {
                        case 1: System.Console.WriteLine(); return 1;
                        default:
                        {
                            return 2;
                        }
                    }
                }
            }
            """,
            """
            class C
            {
                static int M(int kind)
                {
                    switch (kind)
                    {
                        case 1:
                            {
                                System.Console.WriteLine();
                                return 1;
                            }
                        default:
                        {
                            return 2;
                        }
                    }
                }
            }
            """);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task ElseAfterExit(string lineBreak)
    {
        await KeepsLineEnding<EarlyReturnLayoutAnalyzer, EarlyReturnLayoutCodeFixProvider>(
            EarlyReturnLayoutAnalyzer.Rule.Id,
            lineBreak,
            """
            class C
            {
                static int M(bool flag)
                {
                    if (flag) {
                        return 1;
                    } else {
                        System.Console.WriteLine();
                        return 2;
                    }
                }
            }
            """,
            """
            class C
            {
                static int M(bool flag)
                {
                    if (flag)
                    {
                        return 1;
                    }
                    System.Console.WriteLine();
                    return 2;
                }
            }
            """);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task ExceptionContext(string lineBreak)
    {
        await KeepsLineEnding<ExceptionContextAnalyzer, ExceptionContextCodeFixProvider>(
            ExceptionContextAnalyzer.Rule.Id,
            lineBreak,
            """
            class C
            {
                static int Untouched( int x )=>x;
                static void M(string field, int count)
                {
                    throw new System.NotSupportedException($"Unknown field {field}: {count}");
                }
            }
            """,
            """
            class C
            {
                static int Untouched( int x )=>x;
                static void M(string field, int count)
                {
                    throw new UnknownFieldException(field, count);
                }
                internal sealed class UnknownFieldException : global::System.NotSupportedException
                {
                    public string Field { get; }
                    public int Count { get; }
                    public UnknownFieldException(string field, int count) : base($"Unknown field {field}: {count}")
                    {
                        Field = field;
                        Count = count;
                    }
                }
            }
            """);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task ExpressionBody(string lineBreak)
    {
        await KeepsLineEnding<UseBlockBodyOrExpressionBodyAnalyzer, ExpressionBodyCodeFixProvider>(
            RoslynatorIds.BlockOrExpressionBody,
            lineBreak,
            """
            class C
            {
                static int M(int value) => System.Math.Abs(
                    value);
            }
            """,
            """
            class C
            {
                static int M(int value)
                {
                    return System.Math.Abs(
                        value);
                }
            }
            """,
            [("roslynator_body_style", "block"), ("dotnet_diagnostic.RCS1016.severity", "warning")]);
    }

    [Fact]
    public async Task ExpressionBodyKeepsTheLayoutOfTheReusedExpression()
    {
        var outcome = await ExpressionBodies()
            .WithSource("""
                using System;
                using System.Runtime.CompilerServices;
                public static class C
                {
                    static string Text(Func<int> value, [CallerArgumentExpression("value")] string text = "") { return text; }
                    public static string Run() => Text(() => { if (Environment.NewLine == "") { } return 1; });
                }
                """)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnSingle()
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("{ if (Environment.NewLine == \"\") { } return 1; }", outcome.Text);
    }

    [Fact]
    public async Task ExpressionBodyKeepsTheLayoutOfTheThrownExpression()
    {
        var outcome = await ExpressionBodies()
            .WithSource("""
                using System;
                using System.Runtime.CompilerServices;
                public static class C
                {
                    static Exception Error(Func<int> value, [CallerArgumentExpression("value")] string text = "") { return new Exception(text); }
                    public static string Run() => throw Error(() => { if (Environment.NewLine == "") { } return 1; });
                }
                """)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains("throw Error(() => { if (Environment.NewLine == \"\") { } return 1; });", outcome.Text);
    }

    [Theory]
    [InlineData("\n", "crlf", "\r\n")]
    [InlineData("\r\n", "lf", "\n")]
    public async Task InsertedBreaksUseTheConfiguredLineEnding(string existing, string setting, string generated)
    {
        var initializer = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithOption("end_of_line", setting)
            .WithSource("class C { public int A; static C M() => new C { A = 1 }; }" + existing)
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .RunAsync();
        AssertInsertedBreaks(initializer.Text);

        var chain = await Fixes.For<FluentChainLayoutAnalyzer, FluentChainLayoutCodeFixProvider>(Projects.Preview)
            .WithOption("end_of_line", setting)
            .WithSource("class C { static string M(string s) => s.Trim().ToLower().ToUpper().Trim(); }" + existing)
            .Fix(FluentChainLayoutAnalyzer.Rule).OnEach()
            .ExpectCompiles()
            .RunAsync();
        AssertInsertedBreaks(chain.Text);

        void AssertInsertedBreaks(string text)
        {
            Assert.EndsWith("}" + existing, text);
            var inserted = text[..^existing.Length];
            Assert.Contains(generated, inserted);
            Assert.Equal(inserted.ReplaceLineEndings(generated), inserted);
        }
    }

    [Theory]
    [InlineData("\n", "crlf", "\r\n")]
    [InlineData("\r\n", "lf", "\n")]
    public async Task InsertedStatementsUseTheConfiguredLineEnding(string existing, string setting, string generated)
    {
        var literal = await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.Preview)
            .WithOption("end_of_line", setting)
            .WithSource("""
                class C
                {
                    static byte[] M()
                    {
                        return System.Text.Encoding.UTF8.GetBytes("abc");
                    }
                }
                """.ReplaceLineEndings(existing))
            .Fix(Utf8LiteralAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .RunAsync();
        Assert.Contains($"\"abc\"u8.ToArray();{generated}        return ret;{existing}", literal.Text);

        var operation = await Fixes.StatementOperations()
            .WithOption("end_of_line", setting)
            .WithSource("""
                class C
                {
                    static int Get(int value) { return value; }
                    static int M(int a)
                    {
                        return Get(Get(Get(a)));
                    }
                }
                """.ReplaceLineEndings(existing))
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).OnEach()
            .ExpectCompiles()
            .RunAsync();
        var body = operation.Text[(operation.Text.IndexOf("M(int a)", StringComparison.Ordinal) + 8)..];
        var inserted = body[(body.IndexOf('{') + 1)..body.IndexOf("return", StringComparison.Ordinal)].TrimStart();
        Assert.Contains(generated, inserted);
        Assert.Equal(inserted.ReplaceLineEndings(generated), inserted);
    }

    [Fact]
    public async Task InsertedBreaksInAFileOnOneLineUseTheDefaultLineEnding()
    {
        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource("class C { public int A; static C M() => new C { A = 1 }; }")
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains(Environment.NewLine, outcome.Text);
        Assert.Equal(outcome.Text.ReplaceLineEndings(), outcome.Text);
    }

    private const string LambdaOnOneLine = "() => { if (System.Environment.NewLine == \"\") { } return 1; }";

    [Fact]
    public async Task ExpressionBodyKeepsTheLayoutOfTheConstructorInitializer()
    {
        var outcome = await ExpressionBodies()
            .WithSource($$"""
                class Base
                {
                    protected Base(System.Func<int> value) { }
                }
                class C : Base
                {
                    C() : base({{LambdaOnOneLine}}) => System.Console.WriteLine(
                        1);
                }
                """)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains($"base({LambdaOnOneLine})", outcome.Text);
    }

    [Fact]
    public async Task ExpressionBodyKeepsACommentAfterTheReturnType()
    {
        var outcome = await ExpressionBodies()
            .WithSource("""
                class C
                {
                    static int
                    // Comment
                    M(int x) => System.Math.Abs(
                        x);
                }
                """)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains("static int\n    // Comment\n    M(int x)\n    {", outcome.Text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task RequiredBracesKeepTheLayoutOfTheStatement()
    {
        var outcome = await Fixes.For<BracesAndCastSpacingAnalyzer, BracesAndCastSpacingCodeFixProvider>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    static System.Func<int> M(bool flag)
                    {
                        if (flag)
                            return {{LambdaOnOneLine}};
                        return () => 2;
                    }
                }
                """)
            .Fix(BracesAndCastSpacingAnalyzer.BracesRule).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains($"return {LambdaOnOneLine};", outcome.Text);
    }

    [Fact]
    public async Task ElseAfterExitKeepsTheLayoutOfTheBranches()
    {
        var outcome = await Fixes.For<EarlyReturnLayoutAnalyzer, EarlyReturnLayoutCodeFixProvider>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    static System.Func<int> M(bool flag)
                    {
                        if (flag) {
                            return {{LambdaOnOneLine}};
                        } else {
                            return {{LambdaOnOneLine}};
                        }
                    }
                }
                """)
            .Fix(EarlyReturnLayoutAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Equal(3, outcome.Text.Split($"return {LambdaOnOneLine};").Length);
    }

    private static CodeFixTestBuilder<UseBlockBodyOrExpressionBodyAnalyzer, ExpressionBodyCodeFixProvider, DefaultVerifier> ExpressionBodies() =>
        Fixes.For<UseBlockBodyOrExpressionBodyAnalyzer, ExpressionBodyCodeFixProvider>(Projects.Preview)
            .WithOption("roslynator_body_style", "block")
            .WithOption("dotnet_diagnostic.RCS1016.severity", "warning");

    private static async Task KeepsLineEnding<TAnalyzer, TCodeFix>(
        string diagnosticId,
        string lineBreak,
        string source,
        string expected,
        (string Name, string Value)[]? options = null)
        where TAnalyzer : DiagnosticAnalyzer, new()
        where TCodeFix : CodeFixProvider, new()
    {
        var test = (options ?? []).Aggregate(
            Fixes.For<TAnalyzer, TCodeFix>(Projects.Preview),
            (chain, option) => chain.WithOption(option.Name, option.Value));

        var outcome = await test
            .WithSource(source.ReplaceLineEndings(lineBreak))
            .Fix(diagnosticId).OnSingle()
            .ExpectCompiles()
            .RunAsync();

        Assert.Equal(expected.ReplaceLineEndings(lineBreak), outcome.Text);
    }
}
