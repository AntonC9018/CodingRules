using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class CompoundPredicateIntegrationTests
{
    [Fact]
    public async Task SharedPackageFixtureHasExactFindingsAndRetainsBehaviorAfterBothFixes()
    {
        var compound = CompoundPredicateSamples.Compound;
        var deep = CompoundPredicateSamples.Deep;

        var outcome = await Fixes.CompoundPredicates()
            .WithSource(CompoundPredicateSamples.Findings)
            .WithAdditionalSource("Accepted.cs", CompoundPredicateSamples.Accepted)
            .WithAdditionalSource("Runtime.cs", CompoundPredicateSamples.Runtime)
            .ExpectOutput("lab0|lab1|lab2|True|True|True|False|True|True|True|True")
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, compound, CompoundPredicateCodeFixProvider.BlockKey)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, deep, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(compound)
            .ExpectCompiles()
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(deep)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Equal(CompoundPredicateSamples.Accepted, await outcome.GetTextAsync("Accepted.cs"));
    }

    [Theory]
    [InlineData(ReportDiagnostic.Warn, DiagnosticSeverity.Warning)]
    [InlineData(ReportDiagnostic.Error, DiagnosticSeverity.Error)]
    [InlineData(ReportDiagnostic.Suppress, null)]
    public async Task SeverityIsIndependentOfExistingPipelineRules(ReportDiagnostic severity, DiagnosticSeverity? expected)
    {
        var nested = TestSpan.Create("Read(Read(id))");
        var projection = TestSpan.Create($"id => new Item({nested})");
        var predicate = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");

        var test = Analyzers.For<CompoundPredicateAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfCompoundPredicates())
            .WithSeverity(severity)
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    sealed record Item(int Value);
                    static int Read(int value) => value;
                    static object Projection(int[] ids) => ids.Select({{projection}});
                    static bool Predicate(int[] ids) => ids.Any({{predicate}});
                }
                """)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested);

        if (expected is not null)
        {
            test = test.ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate, expected);
        }

        await test.RunAsync();
    }

    [Theory]
    [InlineData("netstandard.dll", false)]
    [InlineData("netstandard.dll", true)]
    [InlineData("netstandard2.1.dll", false)]
    [InlineData("netstandard2.1.dll", true)]
    public async Task ActualReferenceFrameworkDefinitionsAndSourceLookalikes(string reference, bool shadow)
    {
        var predicate = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");
        var source = "using System.Linq; class C { static bool M(int[] ids) => "
            + $"ids.Any({predicate}); }}"
            + (shadow ? "namespace System.Linq { static class Enumerable { "
                + "public static bool Any<T>(this T[] source, System.Func<T, bool> predicate) => true; }}" : "");
        var path = Path.Combine(AppContext.BaseDirectory, "References", reference);
        var project = RoslynTestProject.Referencing(MetadataReference.CreateFromFile(path));

        var test = Analyzers.For<CompoundPredicateAnalyzer>(project)
            .WithSource(source);
        if (!shadow)
        {
            test = test.ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate);
        }

        await test.RunAsync();
    }
}
