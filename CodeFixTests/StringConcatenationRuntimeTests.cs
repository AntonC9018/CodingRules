using System.Reflection;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed partial class StringConcatenationTests
{
    [Theory]
    [InlineData("Next(\"a\") + Next(null)", "a,null|a")]
    [InlineData("Next(null) + Next(\"b\")", "null,b|b")]
    [InlineData("Next(null) + Next(null)", "null,null|")]
    [InlineData("Next(\"a\") + (Next(\"b\") + Next(\"c\"))", "a,b,c|abc")]
    [InlineData("Next(\"a\") + Fail() + Next(\"skipped\")", "a,throw|failed")]
    public async Task PreservesLeftToRightEvaluationNullsAndExceptions(string expression, string expected)
    {
        var span = TestSpan.Create(expression);
        var source = """
            using System;
            using System.Collections.Generic;
            public static class C
            {
                static readonly List<string> trace = new();
                static string? Next(string? value) { trace.Add(value ?? "null"); return value; }
                static string Fail() { trace.Add("throw"); throw new InvalidOperationException(); }
                public static string Run()
                {
                    trace.Clear();
                    string result;
                    try { result = EXPRESSION; }
                    catch (InvalidOperationException) { result = "failed"; }
                    return string.Join("|", string.Join(",", trace), result);
                }
            }
            """.Replace("EXPRESSION", expression).Mark(span);

        await StringConcatenations()
            .WithSource(source)
            .ExpectOutput(expected)
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span)
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("\"{\\\"quoted\\\"}\\n\\t\\\\\"")]
    [InlineData("@\"{\"\"quoted\"\"}\n\\\"")]
    [InlineData("\"\"\"{\"raw\"}\\\"\"\"")]
    [InlineData("\"\\0\\u2028\\u2029\"")]
    public async Task PreservesRegularVerbatimAndRawLiteralValues(string literal)
    {
        var span = TestSpan.Create($"{literal} + text + {literal}");
        var source = """
            public static class C
            {
                public static string Run()
                {
                    string? text = null;
                    return LITERAL + text + LITERAL;
                }
            }
            """.Replace("LITERAL", literal).Mark(span);

        await StringConcatenations()
            .WithSource(source)
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span)
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task PreservesSelectedStringOverloadAgainstHandlerAndFormattableAlternatives()
    {
        var span = TestSpan.Create("Next() + \".lock\"");
        var test = StringConcatenations()
            .WithSource($$"""
                using System;
                using System.Runtime.CompilerServices;
                [InterpolatedStringHandler]
                public ref struct Handler
                {
                    public Handler(int literalLength, int formattedCount) { }
                    public void AppendLiteral(string value) { }
                    public void AppendFormatted<T>(T value) { }
                }
                public static class C
                {
                    static string Choose(string value) => value;
                    static string Choose(Handler value) => "handler";
                    static string Choose(FormattableString value) => "formattable";
                    static string Choose(object value) => "object";
                    static string Next() => "file";
                    public static string Run() => Choose({{span}});
                }
                """)
            .ExpectOutput("file.lock")
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span);

        var original = await test.RunAsync();
        var fixedOutcome = await test
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Equal(await Bindings(original.Document), await Bindings(fixedOutcome.Document));
    }

    [Theory]
    [InlineData(false, "gate:False")]
    [InlineData(true, "gate:True,next,append:file.lock")]
    public async Task KeepsConcatenationInsideGatedAndShortCircuitingHandler(bool enabled, string expected)
    {
        var span = TestSpan.Create("Next() + \".lock\"");
        var source = """
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            [InterpolatedStringHandler]
            public ref struct Handler
            {
                public Handler(int literalLength, int formattedCount, bool enabled, out bool shouldAppend)
                { C.Trace.Add($"gate:{enabled}"); shouldAppend = enabled; }
                public bool AppendFormatted(string value) { C.Trace.Add($"append:{value}"); return false; }
            }
            public static class C
            {
                public static readonly List<string> Trace = new();
                static string Next() { Trace.Add("next"); return "file"; }
                static string Later() { Trace.Add("later"); return "wrong"; }
                static void Use(bool enabled, [InterpolatedStringHandlerArgument("enabled")] ref Handler handler) { }
                public static string Run()
                {
                    Trace.Clear();
                    Use(ENABLED, $"{Next() + ".lock"}{Later()}");
                    return string.Join(",", Trace);
                }
            }
            """.Replace("ENABLED", enabled ? "true" : "false").Mark(span);

        var test = StringConcatenations()
            .WithSource(source)
            .ExpectOutput(expected)
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span);

        var original = await test.RunAsync();
        var fixedOutcome = await test
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Equal(await Bindings(original.Document), await Bindings(fixedOutcome.Document));
    }

    [Theory]
    [InlineData("(file + \".lock\").Length.ToString()", "9")]
    [InlineData("(file + \".lock\")?[0].ToString() ?? \"missing\"", "f")]
    [InlineData("(true ? file : null) + \".lock\"", "file.lock")]
    [InlineData("file + (file = \"changed\")", "filechanged")]
    public async Task PreservesReceiverGroupingAndComplexStringOperands(string expression, string expected)
    {
        var source = """
            public static class C
            {
                public static string Run()
                {
                    string file = "file";
                    return EXPRESSION;
                }
            }
            """.Replace("EXPRESSION", expression);

        await StringConcatenations()
            .WithSource(source)
            .ExpectOutput(expected)
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule)
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task SingleActionIsExportedAndIdempotentAfterSaving()
    {
        Assert.NotNull(typeof(StringConcatenationCodeFixProvider).GetCustomAttribute<ExportCodeFixProviderAttribute>());
        var span = TestSpan.Create("file + \".lock\"");
        var outcome = await StringConcatenations()
            .WithSource($$"""class C { string M(string file) => {{span}}; }""")
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span)
            .ExpectFixes(StringConcatenationAnalyzer.Rule, span, DiagnosticIds.StringConcatenation)
            .Fix(StringConcatenationAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = await outcome.Document.GetSyntaxRootAsync();
        Assert.Single(root!.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>());
    }

    private static CodeFixTestBuilder<StringConcatenationAnalyzer, StringConcatenationCodeFixProvider, DefaultVerifier> StringConcatenations()
    {
        return Fixes.For<StringConcatenationAnalyzer, StringConcatenationCodeFixProvider>(Projects.Preview);
    }
}
