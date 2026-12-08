using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SentinelClassificationTests
{
    [Theory]
    [InlineData("public", "text.IndexOf('x')")]
    [InlineData("internal", "text.LastIndexOf('x')")]
    [InlineData("protected", "new System.Collections.Generic.List<string>().IndexOf(text)")]
    [InlineData("private protected", "new System.Collections.Generic.List<string>().LastIndexOf(text)")]
    public async Task OwnedApiUsesDeclaredVisibilityAndActualSearchContracts(string visibility, string result)
    {
        var returnType = TestSpan.Create("int");

        await Fixes.Sentinels()
            .WithSource($"class Outer {{ private class C {{ {visibility} {returnType} Find(string text) => {result}; }} }}")
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, returnType)
            .ExpectNoFix(PrimitiveSentinelAnalyzer.ApiRule, returnType)
            .RunAsync();
    }

    [Theory]
    [InlineData("public int Value => \"abc\".IndexOf('x');")]
    [InlineData("public int Value { get { return \"abc\".IndexOf('x'); } }")]
    [InlineData("public int this[string text] => text.IndexOf('x');")]
    [InlineData("public static int operator +(C a, C b) => \"abc\".IndexOf('x');")]
    [InlineData("public static implicit operator int(C a) => \"abc\".IndexOf('x');")]
    public async Task ApiHosts(string member)
    {
        var returnType = TestSpan.Create("int");

        await Analyze(("class C { " + member + " }").Mark(returnType))
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, returnType)
            .RunAsync();
    }

    [Theory]
    [InlineData("public int Delta(bool down) => down ? -1 : 1;")]
    [InlineData("public int Missing() => -1;")]
    [InlineData("public int Count() => 0;")]
    [InlineData("public bool Try(out int value) { value = default; return false; }")]
    [InlineData("public int? Find(string text) => text.IndexOf('x');")]
    [InlineData("public bool Has(string text) => text.IndexOf('x') >= 0;")]
    [InlineData("public int Find(string text) => text.IndexOf('x') + 1;")]
    [InlineData("public int Find(string text) => System.Array.IndexOf(new[] { text }, text);")]
    [InlineData("public int Find(string text) => new System.Collections.Generic.List<string>().BinarySearch(text);")]
    [InlineData("public int Find(string text) => IndexOf(text); private int IndexOf(string text) => -1;")]
    [InlineData("private int A() => B(); private int B() => A(); public int Find() => A();")]
    [InlineData("public async System.Threading.Tasks.Task<int> Find(string text) { await System.Threading.Tasks.Task.Yield(); return text.IndexOf('x'); }")]
    public async Task NoLiteralNameOrTransformedResultHeuristics(string member)
    {
        await Analyze("class C { " + member + " }").RunAsync();
    }

    [Theory]
    [InlineData("return Search(values, target);")]
    [InlineData("return (Search(values, target));")]
    [InlineData("var value = Search(values, target); return value;")]
    [InlineData("var value = Search(values, target); int alias = value; return alias;")]
    [InlineData("if (target.Length > 0) { return Search(values, target); } throw new System.Exception();")]
    [InlineData("var value = Search(values, target); if (value < 0) { System.Console.WriteLine(\"missing\"); } return value;")]
    [InlineData("var value = Search(values, target); if (Search(values, target) < 0) return -1; return value;")]
    [InlineData("var value = Search(values, target); if (value == 1) throw new System.Exception(); return value;")]
    public async Task ProvenHelpersNeedAnExplicitSentinelReturn(string body)
    {
        var source = "class C { " + SentinelSources.Loop + " private int Forward(string[] values, string target) { " + body + " } }";

        await Fixes.Sentinels()
            .WithSource(source)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("if (value < 0) return -1; return value;")]
    [InlineData("if (value >= 0) return value; return -1;")]
    [InlineData("if (-1 == value) return -1; return value;")]
    [InlineData("if (!(0 <= value)) return -1; return value;")]
    [InlineData("const int missing = -1; if (value == missing) return -1; return value;")]
    [InlineData("if (value < 0) throw new System.Exception(); return value;")]
    public async Task FlowRefinesBothDirectionsAndThrowingAbsence(string body)
    {
        var source = "class C { " + SentinelSources.Loop
            + " private int Forward(string[] values, string target) { var value = Search(values, target); " + body + " } }";

        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task SuccessOnlySummaryDoesNotPropagateAbsence()
    {
        var source = "class C { " + SentinelSources.Loop
            + " private int Found(string[] values, string target) { var value = Search(values, target); if (value < 0) throw new System.Exception(); return value; }"
            + " public int Find(string[] values, string target) => Found(values, target);"
            + " private int Forward(string[] values, string target) => Found(values, target); }";

        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task ApiOwnerDominatesAndSeverityNoneExposesForwarding()
    {
        var returnType = TestSpan.Create("int");
        var searchCall = TestSpan.Create("Search(values, target)");

        await Analyze($"class C {{ {SentinelSources.Loop} public {returnType} Find(string[] values, string target) => Search(values, target); }}")
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, returnType)
            .RunAsync();

        await Analyze($"class C {{ {SentinelSources.Loop} public int Find(string[] values, string target) => {searchCall}; }}")
            .WithSeverity(PrimitiveSentinelAnalyzer.ApiRule, ReportDiagnostic.Suppress)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, searchCall)
            .RunAsync();
    }

    [Fact]
    public async Task PartialDeclarationReportsOnceAtSharedReturnType()
    {
        var returnType = TestSpan.Create("int");
        var source = $$"""
            partial class C
            {
                public partial {{returnType}} Find(string text);
                public partial int Find(string text)
                {
                    var result = text.IndexOf('x');
                    if (result < 0) return -1;
                    return result;
                }
            }
            """;

        await Analyze(source)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, returnType)
            .RunAsync();
    }

    [Theory]
    [InlineData("var value = Search(values, target); value++; return value;")]
    [InlineData("var value = Search(values, target); Mutate(ref value); return value;")]
    [InlineData("var value = Search(values, target); System.Func<int> captured = () => value; return value;")]
    [InlineData("var value = Search(values, target); if (target.Length > 0) value = 7; return value;")]
    [InlineData("var value = Search(values, target); while (value < 0) return -1; return value;")]
    public async Task UnknownProvenanceIsSkipped(string body)
    {
        var source = "class C { " + SentinelSources.Loop
            + " static void Mutate(ref int value) { value++; } private int Forward(string[] values, string target) { " + body + " } }";

        await Analyze(source).RunAsync();
    }

    private static AnalyzerTestBuilder<PrimitiveSentinelAnalyzer, DefaultVerifier> Analyze(string source)
    {
        return Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview).WithSource(source);
    }
}
