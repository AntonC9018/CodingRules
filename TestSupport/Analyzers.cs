using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;

namespace CodingRules;

internal static class Analyzers
{
    /// <summary>Starts an analyzer test. Its source must compile and have exactly the expected diagnostics.</summary>
    public static AnalyzerTestBuilder<TAnalyzer, DefaultVerifier> For<TAnalyzer>(RoslynTestProject? project = null)
        where TAnalyzer : DiagnosticAnalyzer, new()
    {
        return new AnalyzerTestBuilder<TAnalyzer, DefaultVerifier>(project ?? Projects.CSharp12);
    }
}
