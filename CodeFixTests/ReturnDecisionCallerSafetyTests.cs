using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReturnDecisionCallerSafetyTests
{
    [Theory]
    [InlineData("Ready")]
    [InlineData("stop ? true : Ready")]
    public async Task LaterCallerLineObservationKeepsReturnsUnchanged(string decision)
    {
        var source = """
            using System.Runtime.CompilerServices;
            class C
            {
                static bool Ready => true;
                static bool Pick(bool stop)
                {
                    if (stop) { return false; }
                    return DECISION;
                }
                static int Later() => Line();
                static int Line([CallerLineNumber] int line = 0) => line;
            }
            """.Replace("DECISION", decision);

        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task ImplicitIndexerCallerInformationKeepsTheReturnUnchanged()
    {
        const string source = """
            using System.Runtime.CompilerServices;
            class C
            {
                bool this[string key, [CallerLineNumber] int line = 0] => true;
                bool Pick(bool stop)
                {
                    if (stop) { return false; }
                    return this["ready"];
                }
            }
            """;

        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task ExplicitCallerLineValuesDoNotHideSafePropertyDecisions()
    {
        var ready = TestSpan.Create("Ready");
        var source = $$"""
            using System.Runtime.CompilerServices;
            class C
            {
                static bool Ready => true;
                static bool Pick(bool stop)
                {
                    if (stop) { return false; }
                    return {{ready}};
                }
                static int Later() => Line(41);
                static int Line([CallerLineNumber] int line = 0) => line;
            }
            """;

        await Analyze(source)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, ready)
            .RunAsync();
    }

    private static AnalyzerTestBuilder<StatementOperationAnalyzer, DefaultVerifier> Analyze(string source)
    {
        return Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource(source);
    }
}
