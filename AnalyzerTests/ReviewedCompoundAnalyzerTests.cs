using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedCompoundAnalyzerTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task ReportsOnlyFindingsWithAnyLineEnding(string newLine)
    {
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(InlineConditionSamples.Findings.ReplaceLineEndings(newLine))
            .WithAdditionalSource("Accepted.cs", InlineConditionSamples.Accepted.ReplaceLineEndings(newLine))
            .RunAsync();
    }
}
