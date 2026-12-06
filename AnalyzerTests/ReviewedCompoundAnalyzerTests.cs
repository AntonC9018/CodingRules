using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedCompoundAnalyzerTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task SharedConsumerFixturesHaveExactFindingsAndAcceptedCases(string newLine)
    {
        var findings = ConsumerFixture.Read("ReviewedConditions", "Findings.cs").ReplaceLineEndings(newLine);
        var accepted = ConsumerFixture.Read("ReviewedConditions", "Accepted.cs").ReplaceLineEndings(newLine);

        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", accepted)
            .ExpectDiagnostics(FindingMarkers.Read(findings))
            .RunAsync();
    }

    [Theory]
    [InlineData(ReportDiagnostic.Suppress)]
    [InlineData(ReportDiagnostic.Error)]
    public async Task SharedFixturesHonorSeverity(ReportDiagnostic severity)
    {
        var findings = ConsumerFixture.Read("ReviewedConditions", "Findings.cs");
        var accepted = ConsumerFixture.Read("ReviewedConditions", "Accepted.cs");
        var level = severity == ReportDiagnostic.Suppress ? "none" : "error";
        var config = "root = true\n[*.cs]\n" + string.Join("\n",
            new[] { "CR0200", "CR0201", "CR0202", "CR0203", "CR0204" }
                .Select(id => $"dotnet_diagnostic.{id}.severity = {level}"));
        var test = Analyzers.For<InlineConditionAnalyzer>()
            .WithEditorConfig(config)
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", accepted);

        if (severity != ReportDiagnostic.Suppress)
        {
            test = test.ExpectDiagnostics(FindingMarkers.Read(findings)
                .Select(result => result.WithSeverity(DiagnosticSeverity.Error)));
        }

        await test.RunAsync();
    }
}
