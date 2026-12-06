using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class RepeatedFormattingAnalyzerTests : AnalyzerPolicyTests<RepeatedFormattingAnalyzer>
{
    protected override DiagnosticDescriptor Rule => RepeatedFormattingAnalyzer.Rule;

    [Fact]
    public async Task ReportsPinnedCalendarShapeAndAcceptsReviewedSemanticDistinctions()
    {
        var findings = ConsumerFixture.Read("RepeatedFormatting", "Findings.cs");
        var outcome = await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", ConsumerFixture.Read("RepeatedFormatting", "Accepted.cs"))
            .ExpectDiagnostics(FindingMarkers.Read(findings))
            .RunAsync();

        Assert.Equal(7, outcome.Diagnostics.Length);
        Assert.All(outcome.Diagnostics, diagnostic =>
        {
            Assert.Contains("candidate", diagnostic.GetMessage());
            Assert.Contains("shared meaning", diagnostic.GetMessage());
            var first = Assert.Single(diagnostic.AdditionalLocations);
            Assert.True(first.SourceSpan.Start < diagnostic.Location.SourceSpan.Start);
        });
        Assert.EndsWith("docs/agent-coding-rules.md#review-duplication-by-meaning", RepeatedFormattingAnalyzer.Rule.HelpLinkUri);
    }

    [Theory]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(\"o\", p)", 1)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(\"O\", p)", 0)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(\"o\", q)", 0)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(\"o\", null)", 0)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(format: \"o\", provider: p)", 1)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(provider: p, format: \"o\")", 1)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(Format, p)", 1)]
    [InlineData("a.ToString(\"o\", p)", "b.ToString(format, p)", 0)]
    [InlineData("a.ToString(\"o\", p)", "a.ToString(\"o\", p)", 1)]
    [InlineData("a.ToString(\"o\")", "b.ToString(\"o\")", 0)]
    [InlineData("a.ToString()", "b.ToString()", 0)]
    [InlineData("a.ToString(\"o\", InvariantCulture)", "b.ToString(\"o\", CultureInfo.InvariantCulture)", 1)]
    [InlineData("a.ToString(\"o\", CultureInfo.CurrentCulture)", "b.ToString(\"o\", CultureInfo.CurrentCulture)", 1)]
    [InlineData("a.ToString(\"o\", CultureInfo.InvariantCulture)", "b.ToString(\"o\", CultureInfo.CurrentUICulture)", 0)]
    public async Task ComparesResolvedFormatAndProvider(string first, string second, int count)
    {
        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource("""
                using System;
                using System.Globalization;
                using static System.Globalization.CultureInfo;
                class C
                {
                    const string Format = "o";
                    void M(DateTime a, DateTime b, IFormatProvider p, IFormatProvider q, string format)
                    {
                """ + $"_ = {first}; _ = {second};" + "} }")
            .ExpectDiagnosticCount(Rule, count)
            .RunAsync();
    }

    [Theory]
    [InlineData("p", "p", 1)]
    [InlineData("local", "local", 1)]
    [InlineData("provider", "this.provider", 1)]
    [InlineData("x.provider", "y.provider", 0)]
    [InlineData("x.provider", "x.provider", 1)]
    [InlineData("Provider", "Provider", 0)]
    [InlineData("GetProvider()", "GetProvider()", 0)]
    [InlineData("providers[0]", "providers[0]", 0)]
    public async Task OnlyMatchesKnownProviderSources(string first, string second, int count)
    {
        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource("""
                using System;
                class C
                {
                    IFormatProvider? provider;
                    IFormatProvider? Provider => provider;
                    IFormatProvider? GetProvider() => provider;
                    void M(DateTime a, DateTime b, IFormatProvider p, C x, C y, IFormatProvider[] providers)
                    {
                        var local = p;
                """ + $"_ = a.ToString(\"o\", {first}); _ = b.ToString(\"o\", {second});" + "} }")
            .ExpectDiagnosticCount(Rule, count)
            .RunAsync();
    }

    [Theory]
    [InlineData("a?.ToString(\"o\", null)", "b?.ToString(\"o\", null)", 1)]
    [InlineData("a?.ToString(\"o\", null)", "b.Value.ToString(\"o\", null)", 0)]
    [InlineData("x.Next?.Value?.ToString(\"o\", null)", "y.Next?.Value?.ToString(\"o\", null)", 1)]
    [InlineData("x.Next?.Value?.ToString(\"o\", null)", "b?.ToString(\"o\", null)", 0)]
    public async Task RequiresMatchingNullPropagationShape(string first, string second, int count)
    {
        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource("""
                using System;
                class C
                {
                    C? Next;
                    DateTimeOffset? Value;
                    void M(DateTimeOffset? a, DateTimeOffset? b, C x, C y)
                    {
                """ + $"_ = {first}; _ = {second};" + "} }")
            .ExpectDiagnosticCount(Rule, count)
            .RunAsync();
    }

    [Fact]
    public async Task DoesNotCombineMethodsLocalFunctionsOrDeferredBodies()
    {
        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource("""
                using System;
                partial class C
                {
                    string A(DateTime a) => a.ToString("o", null);
                    string B(DateTime b) => b.ToString("o", null);
                    void M(DateTime a)
                    {
                        _ = a.ToString("o", null);
                        string Local() => a.ToString("o", null);
                        Func<string> lambda = () => a.ToString("o", null);
                        Func<string> anonymous = delegate { return a.ToString("o", null); };
                    }
                }
                """)
            .WithAdditionalSource("Other.cs", "partial class C { string Other(System.DateTime a) => a.ToString(\"o\", null); }")
            .RunAsync();
    }

    [Fact]
    public async Task ReportsLocalFunctionMatchesWithinThatFunctionOnly()
    {
        var reported = TestSpan.Create("b.ToString(\"o\", null)");

        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource($$"""
                using System;
                class C
                {
                    void M(DateTime a, DateTime b)
                    {
                        _ = a.ToString("o", null);
                        void Local()
                        {
                            _ = a.ToString("o", null);
                            _ = {{reported}};
                        }
                    }
                }
                """)
            .ExpectDiagnostic(Rule, reported)
            .RunAsync();
    }

    [Fact]
    public async Task DoesNotGuessFromCustomFormattingMethodsDynamicOrInvalidCode()
    {
        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .AllowCompilerErrors()
            .WithSource("""
                using System;
                class Custom { public string ToString(string format, IFormatProvider? provider) => format; }
                class C
                {
                    void M(Custom a, Custom b, dynamic d, DateTime value)
                    {
                        _ = a.ToString("o", null); _ = b.ToString("o", null);
                        _ = d.ToString("o", null); _ = d.ToString("o", null);
                        _ = value.ToString("o", Missing); _ = value.ToString("o", Missing);
                        _ = value.ToString("o", ); _ = value.ToString("o", );
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task IntraMethodPragmaDoesNotSuppressLaterMatch()
    {
        var third = TestSpan.Create("a.ToString(\"o\", null)");
        await Analyzers.For<RepeatedFormattingAnalyzer>()
            .WithSource($$"""
                class C
                {
                    void M(System.DateTime a)
                    {
                        _ = a.ToString("o", null);
                #pragma warning disable CR1300
                        _ = a.ToString("o", null);
                #pragma warning restore CR1300
                        _ = {{third}};
                    }
                }
                """)
            .ExpectDiagnostic(Rule, third)
            .RunAsync();
    }

    protected override PolicyFinding Finding(string typeName)
    {
        var repeated = TestSpan.Create("a.ToString(\"o\", null)");
        return new PolicyFinding(
            $"class {typeName} {{ void M(System.DateTime a) {{ _ = a.ToString(\"o\", null); _ = {repeated}; }} }}",
            repeated);
    }
}
