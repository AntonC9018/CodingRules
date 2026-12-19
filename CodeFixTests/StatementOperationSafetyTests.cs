using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class StatementOperationSafetyTests
{
    [Theory]
    [InlineData("Use(First(1) + Second(2),\n            detail:\n                \"invocation\")", "static string Use(int value, string detail) => detail;", "invocation")]
    [InlineData("new Item(First(1) + Second(2),\n            detail:\n                \"construction\").Detail", "sealed class Item { public string Detail; public Item(int value, string detail) { Detail = detail; } }", "construction")]
    public async Task LoweringPreservesArgumentSeparatorsAndExpressionTrivia(string expression, string declarations, string expected)
    {
        var nested = TestSpan.Create("First(1) + Second(2)");
        var source = "class C { static int First(int value)=>value; static int Second(int value)=>value; "
            + declarations
            + " public static string Run() { return "
            + expression.Mark(nested)
            + "; } }";

        var outcome = await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectOutput(expected)
            .RunAsync();

        var root = await outcome.Document.GetSyntaxRootAsync();
        var arguments = Assert.Single(root!.DescendantNodes().OfType<ArgumentListSyntax>()
            .Where(argumentList => argumentList.Arguments.Count == 2));
        var firstArgumentEnd = arguments.Arguments[0].GetLocation().GetLineSpan().EndLinePosition;
        var detailArgument = arguments.Arguments[1];
        var detailLabel = detailArgument.NameColon!.GetLocation().GetLineSpan().StartLinePosition;
        var detailValue = detailArgument.Expression.GetLocation().GetLineSpan().StartLinePosition;
        Assert.True(detailLabel.Line > firstArgumentEnd.Line);
        Assert.True(detailValue.Line > detailLabel.Line);
        Assert.True(detailValue.Character >= detailLabel.Character);
    }

    [Theory]
    [InlineData("Use(Get(Get(1 + 1, line: 7), line: 7))", "using System.Runtime.CompilerServices;", "static int Get(int x, [CallerLineNumber] int line = 0) => x;")]
    [InlineData("Use(callback(callback(1 + 1)))", "using System;", "static Func<int,int> callback = x => x;")]
    [InlineData("Use(new Item(Get(1)))", "", "record Item(int Value); static int Get(int value) => value; static int Use(Item x) => x.Value;")]
    [InlineData("UseItem(new(Get(1)))", "", "record Item(int Value); static int Get(int value) => value; static int UseItem(Item x) => x.Value;")]
    [InlineData("Use(System.Convert.ToInt32(\"1\".Trim()))", "", "")]
    [InlineData("Use(Extensions.Get(Extensions.Get(1 + 1)))", "", "")]
    public async Task ResolvedBindingsAndExplicitCallerConstantsHaveSavedFixes(string expression, string imports, string declarations)
    {
        var source = imports
            + "static class Extensions { public static int Get(this int x, int optional=0) => x; } class C { static int Use(int x)=>x; "
            + declarations
            + " static int M() { return "
            + expression
            + "; } }";
        var test = Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                span: null,
                StatementOperationCodeFixProvider.ExpandKey,
                StatementOperationCodeFixProvider.ExtractKey);

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("Use(1.Get())")]
    [InlineData("Use(Get())")]
    public async Task ReducedReceiverAndOmittedCallerDefaultsDoNotCountAsArguments(string expression)
    {
        var source = "using System.Runtime.CompilerServices; static class Extensions { public static int Get(this int x, int optional=0)=>x; } class C { static int Use(int x)=>x; static int Get([CallerLineNumber] int line=0)=>line; static int M()=>"
            + expression
            + "; }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("Use(Get(1))", "static int Get(int x, [System.Runtime.CompilerServices.CallerArgumentExpression(\"x\")] string? text=null)=>x;")]
    [InlineData("Use(Get(1))", "static int Get(int x, [System.Runtime.CompilerServices.CallerMemberName] string member=\"\")=>x;")]
    [InlineData("Use((a ?? Get(1).ToString()).Length)", "static int Get(int x)=>x;")]
    public async Task AffectedCallerAndUnknownValueShapesAreIndividualSkips(string expression, string declarations)
    {
        var source = "class C { static int Use(int x)=>x; "
            + declarations
            + " static int M(string? a)=>"
            + expression
            + "; }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task OutVariableUsedLaterKeepsItsOriginalScopeThroughExpansion()
    {
        var nested = TestSpan.Create("int.TryParse(text, out var value) ? value : 0");
        var source = $$"""
            class C
            {
                static int Use(int x) => x;
                static int M(string text)
                {
                    int result = Use({{nested}});
                    return result + value;
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.ConditionalRule, nested)
            .ExpectFixes(
                StatementOperationAnalyzer.ConditionalRule,
                nested,
                StatementOperationCodeFixProvider.ExpandKey)
            .Fix(StatementOperationAnalyzer.ConditionalRule, StatementOperationCodeFixProvider.ExpandKey).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task MutableStructReceiverStaysAtTheOriginalCallLocation()
    {
        var nested = TestSpan.Create("Get(Get(1 + 1))");
        var source = $$"""
            struct S { public void Use(int x) { } }
            class C
            {
                static int Get(int x) => x;
                static void M(ref S value) { value.Use({{nested}}); }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                nested,
                StatementOperationCodeFixProvider.ExtractKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task BrokenSourceDoesNotCrashTheAnalyzer()
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .AllowCompilerErrors()
            .WithSource("class C { int M() => Missing(Get(,)); }")
            .RunAsync();
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    public async Task FormattingHonorsEditorconfigAndSavedNewlines(string key)
    {
        var nested = TestSpan.Create("Get(Get((a+b)*c))");
        var source = "class C\r\n{\r\n    static int Use(int x) => x;\r\n    static int Get(int x) => x;\r\n    static int M(int a,int b,int c)\r\n    {\r\n        return Use("
            + nested
            + ");\r\n    }\r\n}\r\n";

        var outcome = await Fixes.StatementOperations()
            .WithOption("indent_style", "tab")
            .WithOption("indent_size", "4")
            .WithOption("end_of_line", "lf")
            .WithOption("csharp_new_line_before_open_brace", "all")
            .WithSource(source)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .Fix(StatementOperationAnalyzer.NestedRule, key).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("\n\t", outcome.Text);
    }

    [Fact]
    public async Task UnrecognisedEndOfLineKeepsTheSavedNewlines()
    {
        const string source = "class C\r\n{\r\n    static int Use(int x) => x;\r\n    static int Get(int x) => x;\r\n    static int M(int a,int b,int c)\r\n    {\r\n        return Use(Get(Get((a+b)*c)));\r\n    }\r\n}\r\n";

        var outcome = await Fixes.StatementOperations()
            .WithOption("end_of_line", "unset")
            .WithSource(source)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnSingle()
            .RunAsync();

        Assert.NotEqual(source, outcome.Text);
        Assert.DoesNotContain("\n", outcome.Text.Replace("\r\n", ""));
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey, "\n")]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey, "\r\n")]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey, "\n")]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey, "\r\n")]
    public async Task CallsSpanningLinesKeepTheLineEndingOfTheFile(string key, string lineBreak)
    {
        var source = """
            class C
            {
                static int Use(int x) => x;
                static int Get(int x) => x;
                static int M(int a, int b)
                {
                    return Use(
                        Get(
                            Get(a + b)));
                }
            }
            """.ReplaceLineEndings(lineBreak);

        var outcome = await Fixes.StatementOperations()
            .WithSource(source)
            .Fix(StatementOperationAnalyzer.NestedRule, key).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.NotEqual(source, outcome.Text);
        Assert.Equal(outcome.Text.ReplaceLineEndings(lineBreak), outcome.Text);
    }
}
