using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class TupleDataAnalyzerTests : AnalyzerPolicyTests<TupleDataAnalyzer>
{
    protected override DiagnosticDescriptor Rule => TupleDataAnalyzer.Rule;

    [Fact]
    public async Task ReportsAllSettledCasesAndAcceptsIteratorLocalsAndNamedRecords()
    {
        var findings = ConsumerFixture.Read("TupleData", "Findings.cs");
        var outcome = await Analyzers.For<TupleDataAnalyzer>()
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", ConsumerFixture.Read("TupleData", "Accepted.cs"))
            .ExpectDiagnostics(FindingMarkers.Read(findings))
            .RunAsync();

        Assert.All(outcome.Diagnostics, diagnostic => Assert.Contains("named record struct", diagnostic.GetMessage()));
        Assert.Equal(
            [
                "plan",
                "(string Id, string Action, string? CalendarId, int? DesiredEventIndex)",
                "IEnumerable<(string Id, string Action, string? CalendarId, int? DesiredEventIndex)>",
                "ReadOnlySpan<(string From, string To)>",
                "(int? cycle, QualificationType? qualificationType)",
                "IEnumerable<(T Item, FilteredSchedule Schedule)>",
            ],
            outcome.Diagnostics.Select(diagnostic => outcome.Text.Substring(
                diagnostic.Location.SourceSpan.Start,
                diagnostic.Location.SourceSpan.Length)));
    }

    [Theory]
    [InlineData("private (int, int) M() { return (1, 2); }", "(int, int)")]
    [InlineData("public System.Collections.Generic.IEnumerable<(T, T)> M<T>() { yield return default; }", "System.Collections.Generic.IEnumerable<(T, T)>")]
    [InlineData("public (int, int)[] M() { return []; }", "(int, int)[]")]
    [InlineData("public void M((int, int) input) { }", "(int, int)")]
    [InlineData("public void M() { void Local((int, int) input) { } Local((1, 2)); }", "(int, int)")]
    [InlineData("public void M(System.Collections.Generic.List<(int, int)> input) { }", "System.Collections.Generic.List<(int, int)>")]
    [InlineData("private (int, int)[] table = [];", "table")]
    [InlineData("private System.Collections.Generic.List<(int, int)> table = new();", "table")]
    [InlineData("public (int, int)[] Table { get; } = [];", "(int, int)[]")]
    [InlineData("public void M() { var table = new[] { (1, 2) }; }", "table")]
    [InlineData("public void M() { (int, int)[] first = [], second = []; }", "first", "second")]
    [InlineData("public void M() { System.ReadOnlySpan<(int, int)> table = new (int, int)[] { (1, 2) }; }", "table")]
    public async Task GeneralizesOnlyDeclaredResultsInputsAndCataloguedTupleElements(string member, params string[] reported)
    {
        var spans = reported.Select(TestSpan.Create).ToArray();
        var source = spans.Aggregate("class C { " + member + " }", (code, span) => code.Mark(span));
        var test = Analyzers.For<TupleDataAnalyzer>().WithSource(source);

        await spans.Aggregate(test, (current, span) => current.ExpectDiagnostic(Rule, span)).RunAsync();
    }

    [Fact]
    public async Task ResolvesAliasesAndIgnoresLookalikeCollectionNames()
    {
        var table = TestSpan.Create("table");

        await Analyzers.For<TupleDataAnalyzer>()
            .WithSource($$"""
                using Table = System.Collections.Generic.List<(int, int)>;
                class List<T> { }
                class C
                {
                    public void M()
                    {
                        var {{table}} = new Table();
                        var other = new List<(int, int)>();
                    }
                }
                """)
            .ExpectDiagnostic(Rule, table)
            .RunAsync();
    }

    [Fact]
    public async Task DoesNotBroadenToUncataloguedWrappersOrUnsettledLocalData()
    {
        await Analyzers.For<TupleDataAnalyzer>()
            .WithSource("""
                using System;
                using System.Collections.Generic;
                using System.Linq;
                using System.Threading.Tasks;
                class C
                {
                    public Task<(int, int)> AsyncResult() { return Task.FromResult((1, 2)); }
                    public void M()
                    {
                        (int Left, int Right) pair = (1, 2);
                        (pair.Left, pair.Right) = (pair.Right, pair.Left);
                        var (left, right) = pair;
                        var query = Enumerable.Range(0, 2).Select(value => (value, value));
                        IEnumerable<(int, int)> Local() { yield return (1, 2); }
                        var cells = Local();
                        Func<(int, int), int> selector = input => input.Item1;
                        var nested = new List<List<(int, int)>>();
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task CollectionInsideLocalFunctionIsIndependentOfItsResultException()
    {
        var plan = TestSpan.Create("plan");

        await Analyzers.For<TupleDataAnalyzer>()
            .WithSource($$"""
                using System.Collections.Generic;
                class C
                {
                    public void M()
                    {
                        (int, int) Local()
                        {
                            var {{plan}} = new List<(int, int)>();
                            return (1, 2);
                        }
                        _ = Local();
                    }
                }
                """)
            .ExpectDiagnostic(Rule, plan)
            .RunAsync();
    }

    [Fact]
    public async Task IgnoresUnresolvedTupleElementTypes()
    {
        await Analyzers.For<TupleDataAnalyzer>()
            .AllowCompilerErrors()
            .WithSource("class C { private (Missing, int) M() { return default; } }")
            .RunAsync();
    }

    protected override PolicyFinding Finding(string typeName)
    {
        var reported = TestSpan.Create("(int, int)");
        return new PolicyFinding($"class {typeName} {{ {reported} M() => default; }}", reported);
    }
}
