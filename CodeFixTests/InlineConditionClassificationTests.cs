using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionClassificationTests
{
    [Theory]
    [InlineData("(a > 0 && b > 0) || (ready && text.Length > 0)", "CR0200")]
    [InlineData("a > 0 && b > 0 && ready && text.Length > 0", "CR0201")]
    [InlineData("a > 0 || text.EndsWith(\"x\")", "CR0202")]
    [InlineData("int.Parse(text) > 0", "CR0203")]
    [InlineData("text.StartsWith(\"a\") || text.StartsWith(\"b\") || text.StartsWith(\"c\")", "CR0204")]
    [InlineData("!text.EndsWith(\"a\") && !text.EndsWith(\"b\") && !text.EndsWith(\"c\")", "CR0204")]
    [InlineData("(int.Parse(text) > 0 && ready) || b > 0", "CR0200")]
    public async Task EachReasonHasBothTerminatingFixes(string expression, string id)
    {
        // Expansion applies to a whole returned condition, so both fixes apply there.
        var condition = TestSpan.Create(expression);
        var test = Fixes.InlineConditions()
            .WithSource("class C { bool M(int a, int b, bool ready, string text) { return " + condition + "; } }")
            .ExpectDiagnostic(id, condition)
            .ExpectFixes(
                id,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey);

        await ExpectClean(test.Fix(id, InlineConditionCodeFixProvider.ExtractKey).On(condition));
        await ExpectClean(test.Fix(id, InlineConditionCodeFixProvider.ExpandKey).On(condition));
    }

    [Theory]
    [InlineData("x >= 0 && x <= 100")]
    [InlineData("0 <= x && 100 >= x")]
    [InlineData("x < 0 || x >= 100")]
    [InlineData("!double.IsFinite(x) || x <= 0")]
    [InlineData("double.IsNaN(x) || x < 0")]
    [InlineData("text is not null && text.Length > 0")]
    [InlineData("text is null || !System.IO.File.Exists(text)")]
    [InlineData("text!.StartsWith(\"a\") || text.StartsWith(\"b\")")]
    [InlineData("Unknown(x) && Unknown(x)")]
    [InlineData("a > b && b > a")]
    [InlineData("x is < 0 or > 1")]
    [InlineData("ready & ready & ready")]
    [InlineData("ready | ready | ready")]
    [InlineData("ready ^ ready ^ ready")]
    public async Task ConservativeInvariantAndUnknownNegatives(string expression)
    {
        var source = "class C { bool Unknown(double x) => true; void M(double x, double a, double b, bool ready, string? text) { if (" + expression + ") { } } }";
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("(int.Parse(text) > 0 && ready) || b > 0", DiagnosticIds.MixedConditionOperators, DiagnosticIds.CombinedConditionOperations)]
    [InlineData("text.StartsWith(\"a\") || text.StartsWith(\"b\") || text.StartsWith(\"c\")", DiagnosticIds.RepeatedConditionAlternatives, DiagnosticIds.ExcessConditionChecks)]
    public async Task DisablingHigherReasonExposesEnabledLowerReason(string expression, string disabled, string expected)
    {
        var condition = TestSpan.Create(expression);
        var disabledRule = InlineConditionAnalyzer.Priority.Single(rule => rule.Id == disabled);
        var expectedRule = InlineConditionAnalyzer.Priority.Single(rule => rule.Id == expected);
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSeverity(disabledRule, ReportDiagnostic.Suppress)
            .WithSource("class C { void M(bool ready, int b, string text) { if (" + condition + ") { } } }")
            .ExpectDiagnostic(expectedRule, condition)
            .RunAsync();

        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSeverity(ReportDiagnostic.Suppress)
            .WithSource("class C { void M(bool ready, int b, string text) { if (" + expression + ") { } } }")
            .RunAsync();
    }

    public static IEnumerable<object[]> UnsafeRoots()
    {
        yield return new object[] { "using System; using System.Linq.Expressions; class C { static bool A()=>true; static bool Use(bool x)=>x; Expression<Func<bool>> e = () => Use(A() && A() && A()); }" };
        yield return new object[] { "using System; using System.Linq.Expressions; class C { static bool A()=>true; Expression<Func<bool>> e = () => A() && A() && A(); }" };
        yield return new object[] { "class C { void M(bool a, bool b, bool c, bool d) { if (a /* preserve */ && b && c && d) { } } }" };
        yield return new object[] { "class C { void M(bool a, bool b, bool c, bool d) { goto end; if (a && b && c && d) { } end: ; } }" };
        yield return new object[] { "class C { static bool Use(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(\"condition\")] string text = \"\") => condition; bool M(bool a, bool b, bool c, bool d) => Use(a && b && c && d); }" };
        yield return new object[] { "class C { bool A([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => true; bool M() => A() && A() && A(); }" };
        yield return new object[] { "class C { void M(string text, bool a) { if (a && int.TryParse(text, out var n) && n > 0) { } System.Console.WriteLine(n); } }" };
        yield return new object[] { "// <auto-generated/>\nclass C { void M(bool a, bool b, bool c, bool d) { if (a && b && c && d) { } } }" };
    }

    [Theory]
    [MemberData(nameof(UnsafeRoots))]
    public async Task UnsafeIndividualCasesHaveNoDiagnostic(string source)
    {
        var test = Analyzers.For<InlineConditionAnalyzer>().WithSource(source);
        if (source.Contains("out var n", StringComparison.Ordinal))
        {
            test = test.AllowCompilerErrors();
        }

        await test.RunAsync();
    }

    [Theory]
    [InlineData("int.TryParse(text, out var n) && n > 0", "System.Console.WriteLine(n);", "System.Console.WriteLine(n);")]
    [InlineData("!int.TryParse(text, out var n) || n <= 0", "return;", "System.Console.WriteLine(n);")]
    public async Task OutDeclarationKeepsBodyAndLaterScope(string condition, string body, string later)
    {
        var site = TestSpan.Create(condition);
        await Fixes.InlineConditions()
            .WithSource("class C { void M(string text) { if (" + site + ") { " + body + " } " + later + " } }")
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, site)
            .ExpectFixes(InlineConditionAnalyzer.OperationsRule, site, InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(site)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    private static async Task ExpectClean(CodeFixChain<DefaultVerifier> chain)
    {
        await chain.ExpectCompiles().ExpectNoDiagnostics().RunAsync();
    }
}
