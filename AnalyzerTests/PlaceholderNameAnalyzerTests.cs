using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class PlaceholderNameAnalyzerTests
{
    [Fact]
    public async Task EveryDeclaredPlaceholderIsAWarningNamingItsRole()
    {
        var type = TestSpan.Create("TODO_Type");
        var field = TestSpan.Create("TODO_field");
        var parameter = TestSpan.Create("TODO_parameter");
        var condition = TestSpan.Create("TODO_CONDITION");
        var variable = TestSpan.Create("TODO_VARIABLE_1");
        var calculation = TestSpan.Create("TODO_CALCULATION");
        var pattern = TestSpan.Create("TODO_pattern");

        var outcome = await Analyzers.For<PlaceholderNameAnalyzer>()
            .WithSource($$"""
                class {{type}}
                {
                    int {{field}};
                    static int M(int {{parameter}})
                    {
                        bool {{condition}}() => TODO_parameter > 0;
                        int {{variable}} = TODO_parameter;
                        int {{calculation}}() => TODO_VARIABLE_1 + 1;
                        if (TODO_parameter is var {{pattern}}) return TODO_pattern;
                        return TODO_CONDITION() ? TODO_CALCULATION() : 0;
                    }
                }
                """)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, type)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, field)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, parameter)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, condition)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, variable)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, calculation)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, pattern)
            .RunAsync();

        Assert.Equal(
            [
                "symbol", "symbol", "symbol", "condition",
                "variable", "calculation", "symbol",
            ],
            outcome.Diagnostics.Select(diagnostic => diagnostic.GetMessage().Split(' ')[3]));
        Assert.Equal("Rename this extracted condition to a domain name", outcome.Diagnostics[3].GetMessage());
    }

    [Fact]
    public async Task UsingAliasesAndNamespacesAreDeclarations()
    {
        var alias = TestSpan.Create("TODO_ALIAS");
        var outerNamespace = TestSpan.Create("TODO_NAMESPACE");
        var fileNamespace = TestSpan.Create("TODO_FILE_NAMESPACE");

        await Analyzers.For<PlaceholderNameAnalyzer>()
            .WithSource($$"""
                using {{alias}} = System.String;
                namespace Outer.{{outerNamespace}}
                {
                    class C
                    {
                        static TODO_ALIAS M() => typeof(Outer.TODO_NAMESPACE.C).Name;
                    }
                }
                namespace {{fileNamespace}}.Inner
                {
                }
                """)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, alias)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, outerNamespace)
            .ExpectDiagnostic(PlaceholderNameAnalyzer.Rule, fileNamespace)
            .RunAsync();
    }

    [Fact]
    public async Task ReferencesAndOtherIdentifiersAreAccepted()
    {
        await Analyzers.For<PlaceholderNameAnalyzer>()
            .WithSource("""
                class C
                {
                    static int TODOValue;
                    static int Todo_value;
                    static int M() => TODOValue + Todo_value;
                }
                """)
            .RunAsync();
    }
}
