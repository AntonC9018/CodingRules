using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class StatementOperationConstantTests
{
    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    public async Task IdentityConvertedConstantsStayInline(string key)
    {
        var nested = TestSpan.Create("""Twice(Read("3"))""");
        var source = $$"""
            public class C
            {
                enum Mode { Create }
                const int Limit = 4;
                static int Read(string text) => int.Parse(text);
                static int Twice(int value) => value * 2;
                static string Report(string kind, int value, string detail, Mode mode, int limit, string name)
                {
                    if (kind != "kind" || detail != "detail" || mode != Mode.Create || limit != Limit || name != "C")
                        throw new System.Exception();
                    return value.ToString();
                }
                public static string Run()
                {
                    return Report("kind", {{nested}}, "detail", Mode.Create, Limit, nameof(C));
                }
            }
            """;

        var outcome = await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .ExpectOutput("6")
            .Fix(StatementOperationAnalyzer.NestedRule, key).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        var model = (await outcome.Document.GetSemanticModelAsync())!;
        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var initializers = root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
            .Where(statement => statement.Modifiers.All(token => token.RawKind != (int)SyntaxKind.ConstKeyword))
            .SelectMany(statement => statement.Declaration.Variables)
            .Select(variable => variable.Initializer!.Value);
        Assert.DoesNotContain(initializers, value => model.GetConstantValue(value).HasValue);
    }

    [Theory]
    [InlineData("object", "produce,produce,use")]
    [InlineData("Tag", "convert,produce,produce,use")]
    public async Task BoxingAndUserConversionsKeepTheirEarlierArgumentSnapshot(string parameterType, string expected)
    {
        var nested = TestSpan.Create("Produce(Produce(2))");
        var source = $$"""
            public class C
            {
                static string events = "";
                struct Tag
                {
                    public static implicit operator Tag(int value)
                    {
                        events += "convert,";
                        return new Tag();
                    }
                }
                static int Produce(int value) { events += "produce,"; return value; }
                static void Use({{parameterType}} first, int second) { events += "use"; }
                public static string Run()
                {
                    events = "";
                    Use(1, {{nested}});
                    return events;
                }
            }
            """;

        var outcome = await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .ExpectOutput(expected)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        var declarations = (await outcome.Document.GetSyntaxRootAsync())!.DescendantNodes()
            .OfType<LocalDeclarationStatementSyntax>();
        Assert.Contains(declarations, statement => statement.Declaration.Type.ToString() == parameterType
            && statement.Declaration.Variables.Any(variable => variable.Initializer?.Value.ToString() == "1"));
    }
}
