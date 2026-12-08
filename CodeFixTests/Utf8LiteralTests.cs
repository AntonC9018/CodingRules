using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class Utf8LiteralTests
{
    private const string Prelude = """
        using System;
        using System.IO;
        using System.Linq.Expressions;
        using System.Runtime.CompilerServices;
        using System.Text;
        public static class C
        {
            static int Length(ReadOnlySpan<byte> bytes) => bytes.Length;
            static int Count(byte[] bytes) => bytes.Length;
            static string Text(byte[] bytes, [CallerArgumentExpression("bytes")] string text = "") => text;
            static string SpanText(ReadOnlySpan<byte> bytes, [CallerArgumentExpression("bytes")] string text = "") => text;

        """;

    [Fact]
    public async Task SpanTargetReceivesTheLiteralItself()
    {
        await AssertFix(
            "    static int M() => Length(Encoding.UTF8.GetBytes(\"abc\"));\n}\n",
            "    static int M() => Length(\"abc\"u8);\n}\n");
    }

    [Theory]
    [InlineData("var bytes = Encoding.UTF8.GetBytes(\"abc\"); return bytes;")]
    [InlineData("byte[] bytes; bytes = (Encoding.UTF8.GetBytes(\"abc\")); return bytes;")]
    [InlineData("var holder = new Holder { Bytes = Encoding.UTF8.GetBytes(\"abc\") }; return holder.Bytes;")]
    [InlineData("var all = new byte[1][]; all[0] = Encoding.UTF8.GetBytes(\"abc\"); return all[0];")]
    public async Task ArrayStoredInAByteArrayTargetIsNotReported(string body)
    {
        var source = Prelude
            + "    sealed class Holder { public byte[] Bytes = Encoding.UTF8.GetBytes(\"x\"); public byte[] Other { get; } = Encoding.UTF8.GetBytes(\"y\"); }\n"
            + "    static byte[] M() { " + body + " }\n}\n";

        await Analyzers.For<Utf8LiteralAnalyzer>(Projects.CSharp12)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task ReturnedArrayIsDeclaredAsRet()
    {
        await AssertFix(
            "    static byte[] M()\n    {\n        return Encoding.UTF8.GetBytes(\"abc\");\n    }\n}\n",
            "    static byte[] M()\n    {\n        byte[] ret = \"abc\"u8.ToArray();\n        return ret;\n    }\n}\n");
    }

    [Fact]
    public async Task ReturnedNameAvoidsACollision()
    {
        var span = TestSpan.Create("Encoding.UTF8.GetBytes(\"abc\")");
        var source = Prelude + $$"""
                static object M(int ret)
                {
                    return ({{span}});
                }
            }
            """;

        var outcome = await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.CSharp12)
            .WithSource(source)
            .ExpectDiagnostic(Utf8LiteralAnalyzer.Rule, span)
            .Fix(Utf8LiteralAnalyzer.Rule, Utf8LiteralCodeFixProvider.Key).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var local = Assert.Single(root.DescendantNodes().OfType<VariableDeclaratorSyntax>());
        Assert.NotEqual("ret", local.Identifier.ValueText);
        Assert.Contains("\"abc\"u8.ToArray()", outcome.Text);
    }

    [Fact]
    public async Task ExpressionBodiedMethodReturnsRetFromABlock()
    {
        await AssertFix(
            "    static byte[] M() => Encoding.UTF8.GetBytes(\"abc\"); // marker\n}\n",
            "    static byte[] M()\n    {\n        byte[] ret = \"abc\"u8.ToArray();\n        return ret;\n    } // marker\n}\n");
    }

    [Fact]
    public async Task ExpressionBodiedPropertyReturnsRetFromAGetter()
    {
        await AssertFix(
            "    static byte[] Marker => Encoding.UTF8.GetBytes(\"abc\");\n}\n",
            "    static byte[] Marker\n    {\n        get\n        {\n            byte[] ret = \"abc\"u8.ToArray();\n            return ret;\n        }\n    }\n}\n");
    }

    [Fact]
    public async Task ObjectTargetReadsAPlaceholder()
    {
        await AssertFix(
            "    static object M()\n    {\n        object value = Encoding.UTF8.GetBytes(\"abc\");\n        return value;\n    }\n}\n",
            "    static object M()\n    {\n        byte[] TODO_VARIABLE = \"abc\"u8.ToArray();\n        object value = TODO_VARIABLE;\n        return value;\n    }\n}\n");
    }

    [Theory]
    [InlineData("Text(Encoding.UTF8.GetBytes(\"abc\"))")]
    [InlineData("SpanText(Encoding.UTF8.GetBytes(\"abc\"))")]
    public async Task CallerArgumentExpressionTextIsPreservedByDecliningTheFix(string expression)
    {
        var source = Prelude + "    static string M()\n    {\n        var text = " + expression + ";\n        return text;\n    }\n}\n";

        await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.CSharp12)
            .WithSource(source)
            .ExpectDiagnostic(Utf8LiteralAnalyzer.Rule)
            .ExpectNoFix(Utf8LiteralAnalyzer.Rule)
            .RunAsync();
    }

    [Fact]
    public async Task ExpressionTreeIsNotReported()
    {
        var source = Prelude
            + "    static Expression<Func<int>> M() => () => Count(Encoding.UTF8.GetBytes(\"abc\"));\n}\n";

        await Analyzers.For<Utf8LiteralAnalyzer>(Projects.CSharp12)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task OtherArrayUsesReadAPlaceholderDeclaredBeforeTheStatement()
    {
        var first = TestSpan.Create("Encoding.UTF8.GetBytes(\"abc\")");
        var source = Prelude
            + $"    static int M(Stream stream)\n    {{\n        // Write the marker.\n        stream.Write({first}, 0, 3);\n        return Count(Encoding.UTF8.GetBytes(\"d\"));\n    }}\n}}\n";
        const string expected = Prelude
            + "    static int M(Stream stream)\n    {\n        // Write the marker.\n        byte[] TODO_VARIABLE = \"abc\"u8.ToArray();\n        stream.Write(TODO_VARIABLE, 0, 3);\n        return Count(Encoding.UTF8.GetBytes(\"d\"));\n    }\n}\n";

        var outcome = await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.CSharp12)
            .WithSource(source)
            .ExpectDiagnosticCount(Utf8LiteralAnalyzer.Rule, 2)
            .Fix(Utf8LiteralAnalyzer.Rule, Utf8LiteralCodeFixProvider.Key).On(first)
            .ExpectCompiles()
            .RunAsync();

        Assert.Equal(expected, outcome.Text);
    }

    [Fact]
    public async Task FixAllNumbersPlaceholdersAndKeepsEachArrayFresh()
    {
        var source = Prelude
            + "    public static string Run()\n    {\n        var marker = Count(Encoding.UTF8.GetBytes(\"ab\"));\n"
            + "        var span = Length(Encoding.UTF8.GetBytes(\"abc\"));\n        return marker + \":\" + span + \":\" + Count(Encoding.UTF8.GetBytes(\"d\"));\n    }\n}\n";
        var outcome = await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.CSharp12)
            .WithSource(source)
            .ExpectDiagnosticCount(Utf8LiteralAnalyzer.Rule, 3)
            .Fix(Utf8LiteralAnalyzer.Rule, Utf8LiteralCodeFixProvider.Key).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var byteLocals = root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
            .Where(statement => statement.Declaration.Type.ToString() == "byte[]")
            .SelectMany(statement => statement.Declaration.Variables)
            .Select(variable => variable.Identifier.ValueText)
            .ToArray();
        Assert.Equal(2, byteLocals.Length);
        Assert.Equal(2, byteLocals.Distinct().Count());
        Assert.Contains("\"ab\"u8.ToArray()", outcome.Text);
        Assert.Contains("Length(\"abc\"u8)", outcome.Text);
        Assert.Contains("\"d\"u8.ToArray()", outcome.Text);
    }

    [Theory]
    [InlineData("Count(Encoding.UTF8.GetBytes(text))")]
    [InlineData("Count(Encoding.ASCII.GetBytes(\"abc\"))")]
    [InlineData("Count(Encoding.UTF8.GetBytes(\"a\\uD800\"))")]
    [InlineData("Count(Encoding.UTF8.GetBytes($\"{text}\"))")]
    [InlineData("Count(Encoding.UTF8.GetBytes(\"abc\".ToCharArray()))")]
    public async Task OnlyUtf8EncodingOfAWellFormedStringLiteralIsReported(string expression)
    {
        var source = Prelude + "    static int M(string text) => " + expression + ";\n}\n";

        await Analyzers.For<Utf8LiteralAnalyzer>(Projects.CSharp12)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task LanguageVersionsBeforeUtf8LiteralsAreNotReported()
    {
        var source = Prelude + "    static int M() => Count(Encoding.UTF8.GetBytes(\"abc\"));\n}\n";

        await Analyzers.For<Utf8LiteralAnalyzer>(Projects.CSharp12.WithLanguageVersion(LanguageVersion.CSharp10))
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task UseRepeatedByALambdaIsReportedWithoutAFix()
    {
        var source = Prelude
            + "    static Func<int> M() { Func<int> count = () => Count(Encoding.UTF8.GetBytes(\"abc\")); return count; }\n}\n";

        await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.CSharp12)
            .WithSource(source)
            .ExpectDiagnostic(Utf8LiteralAnalyzer.Rule)
            .ExpectNoFix(Utf8LiteralAnalyzer.Rule)
            .RunAsync();
    }

    private static async Task AssertFix(string body, string expected)
    {
        var span = TestSpan.Create("Encoding.UTF8.GetBytes(\"abc\")");

        await Fixes.For<Utf8LiteralAnalyzer, Utf8LiteralCodeFixProvider>(Projects.CSharp12)
            .WithSource((Prelude + body).Mark(span))
            .ExpectDiagnostic(Utf8LiteralAnalyzer.Rule, span)
            .WithFixedCode(Prelude + expected, Utf8LiteralCodeFixProvider.Key)
            .RunAsync();
    }
}
