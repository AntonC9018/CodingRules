using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionFormattingTests
{
    [Fact]
    public async Task PreferredFunctionHasPinnedLinearGuardOutput()
    {
        var condition = TestSpan.Create("a && b && c && d");
        const string expected = """
            class C
            {
                bool M(bool a, bool b, bool c, bool d)
                {
                    bool TODO_CONDITION()
                    {
                        if (!a)
                        {
                            return false;
                        }
                        if (!b)
                        {
                            return false;
                        }
                        if (!c)
                        {
                            return false;
                        }
                        if (!d)
                        {
                            return false;
                        }
                        return true;
                    }
                    return TODO_CONDITION();
                }
            }
            """;

        await Fixes.InlineConditions()
            .WithSource($$"""
                class C
                {
                    bool M(bool a, bool b, bool c, bool d) => {{condition}};
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .WithFixedCode(expected, InlineConditionCodeFixProvider.ExtractKey)
            .RunAsync();
    }

    [Fact]
    public async Task DirectExpansionHasPinnedLiteralReturns()
    {
        var condition = TestSpan.Create("a && b && c && d");
        const string expected = """
            class C
            {
                bool M(bool a, bool b, bool c, bool d)
                {
                    if (!a)
                    {
                        return false;
                    }
                    if (!b)
                    {
                        return false;
                    }
                    if (!c)
                    {
                        return false;
                    }
                    if (!d)
                    {
                        return false;
                    }
                    return true;
                }
            }
            """;

        await Fixes.InlineConditions()
            .WithSource($$"""
                class C
                {
                    bool M(bool a, bool b, bool c, bool d) => {{condition}};
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .WithFixedCode(expected, InlineConditionCodeFixProvider.ExpandKey)
            .RunAsync();
    }

    [Theory]
    [InlineData(InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData(InlineConditionCodeFixProvider.ExpandKey)]
    public async Task GeneratedCodeUsesConfiguredTabsBracesAndLf(string key)
    {
        var condition = TestSpan.Create("a && b && c && d");
        var source = $"class C\r\n{{\r\n    bool M(bool a, bool b, bool c, bool d) => {condition};\r\n}}\r\n";
        const string config = "root = true\n[*]\nindent_style = tab\nindent_size = 4\nend_of_line = lf\ncsharp_new_line_before_open_brace = none\n";
        var outcome = await Fixes.InlineConditions()
            .WithEditorConfig(config)
            .WithSource(source)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.ExcessRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.ExcessRule, key).On(condition)
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains("\t\tif (!a) {\n", outcome.Text);
        var root = await outcome.Document.GetSyntaxRootAsync();
        var method = root!.DescendantNodes().OfType<MethodDeclarationSyntax>().First();
        Assert.DoesNotContain("\r\n", method.ToFullString());
    }
}
