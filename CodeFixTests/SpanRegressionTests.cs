using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SpanRegressionTests
{
    public static IEnumerable<object[]> LongConditionHosts()
    {
        Func<string, string>[] hosts =
        [
            expr => $$"""static bool F() { if ({{expr}}) return true; return false; }""",
            expr => $$"""static bool F() { var result = {{expr}}; return result; }""",
            expr => $$"""static bool F() { return {{expr}}; }""",
            expr => $$"""static bool F() => {{expr}};""",
            expr => $$"""static bool Property => {{expr}};""",
            expr => $$"""static bool Property { get { return {{expr}}; } }""",
            expr => $$"""static bool F() { bool Local() => {{expr}}; return Local(); }""",
            expr => $$"""static System.Func<bool> F() => () => {{expr}};""",
            expr => $$"""static bool F() { bool result; result = {{expr}}; return result; }""",
            expr => $$"""static int F() => {{expr}} ? 1 : 0;""",
            expr => $$"""static bool F() { while ({{expr}}) return true; return false; }""",
            expr => $$"""static bool F() { for (; {{expr}};) return true; return false; }""",
            expr => $$"""static bool F() { do { a = false; } while ({{expr}}); return a; }""",
            expr => $$"""static bool F() { try { return false; } catch (System.Exception) when ({{expr}}) { return true; } }""",
            expr => $$"""static bool F(int value) { switch (value) { case 0 when {{expr}}: return true; default: return false; } }""",
            expr => $$"""static bool field = {{expr}};""",
            expr => $$"""static bool Property { get; } = {{expr}};""",
        ];

        foreach (var host in hosts)
        {
            foreach (var inspection in new[] { "text.Trim() == \"x\"", "text.Trim().Length > 0" })
            {
                yield return [host($"{inspection} && a && b")];
            }
        }
    }

    [Theory]
    [MemberData(nameof(LongConditionHosts))]
    public async Task LongConditionWhoseRemovedTrimExposesNewOlderReasonOmitsOnlyItsRoot(string host)
    {
        var safe = TestSpan.Create("value.Trim()");
        var source = ("class C { static string text = \" x \"; static bool a = true, b = true; "
            + host
            + " static int Safe(string value) => value.Trim().Length; }").Mark(safe);

        await Fixes.Spans()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfSpans())
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, safe)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule)
            .Fix(SpanTextAnalyzer.Rule).On(safe)
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule)
            .RunAsync();
    }

    [Theory]
    [InlineData("text.Trim() == \"x\"")]
    [InlineData("text.Trim() == \"x\" && a")]
    [InlineData("text.Trim().Length > 0 && a")]
    [InlineData("text.Trim() == \"x\" && a || b")]
    [InlineData("text.Trim() == \"x\" && other.Trim() == \"y\" && a")]
    public async Task ConditionsWithNoNewOlderReasonKeepTheirAction(string condition)
    {
        var first = TestSpan.Create("text.Trim()");
        var source = ("class C { static bool F(string text, string other, bool a, bool b) => " + condition + "; }")
            .Mark(first);
        var test = Fixes.Spans()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfSpans())
            .WithSource(source)
            .ExpectCompiles();

        var original = await test.RunAsync();
        Assert.NotEmpty(original.Diagnostics.Where(item => item.Id == SpanTextAnalyzer.Rule.Id));
        var before = original.Diagnostics
            .Where(item => item.Id != SpanTextAnalyzer.Rule.Id)
            .Select(item => item.Id)
            .ToArray();

        var outcome = await test
            .Fix(SpanTextAnalyzer.Rule).On(first)
            .ExpectCompiles()
            .RunAsync();
        Assert.All(
            outcome.Diagnostics.Where(item => item.Id != SpanTextAnalyzer.Rule.Id),
            item => Assert.Contains(item.Id, before));
    }

    [Theory]
    [InlineData(nameof(InlineConditionAnalyzer.ExcessRule))]
    [InlineData(nameof(InlineConditionAnalyzer.OperationsRule))]
    public async Task DisabledConditionReasonUsesActualDriverPrecedence(string disabledRule)
    {
        var disabled = disabledRule switch
        {
            nameof(InlineConditionAnalyzer.ExcessRule) => InlineConditionAnalyzer.ExcessRule,
            nameof(InlineConditionAnalyzer.OperationsRule) => InlineConditionAnalyzer.OperationsRule,
            _ => throw new ArgumentOutOfRangeException(nameof(disabledRule)),
        };
        var trim = TestSpan.Create("text.Trim()");

        await Fixes.Spans()
            .WithSeverity(disabled, ReportDiagnostic.Suppress)
            .WithSource($"class C {{ bool F(string text, bool a, bool b) => {trim} == \"x\" && a && b; }}")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task DisabledMixedReasonDoesNotHideExposedLongConditionConflict()
    {
        await Analyzers.For<SpanTextAnalyzer>(Projects.CSharp12)
            .WithSeverity(InlineConditionAnalyzer.MixedRule, ReportDiagnostic.Suppress)
            .WithSource("class C { bool F(string text, bool a, bool b) => text.Trim() == \"x\" && a || b; }")
            .RunAsync();
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp7)]
    [InlineData(LanguageVersion.CSharp12)]
    public async Task MemberHelperPreservesOtherPartialStaticImportCallNameofAndCallerDefaults(LanguageVersion language)
    {
        const string otherSource = """
            using static Utility;
            public static class Utility {
                public static int InspectTextLength(string text) => 7;
                public static string Observe(string text = "", [System.Runtime.CompilerServices.CallerMemberName] string member = "",
                    [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => text + ":" + member + ":" + line;
            }
            public partial class C {
                public static string Run() => InspectTextLength(" z ") + ":" + nameof(InspectTextLength) + ":" + Observe();
            }
            public class Derived : C { public static int Other() => InspectTextLength(" z "); }
            """;
        var project = Projects.CSharp12
            .WithLanguageVersion(language)
            .WithNullable(NullableContextOptions.Disable);
        var trim = TestSpan.Create("\" a \".Trim()");

        var outcome = await Fixes.Spans()
            .InProject(project)
            .WithSource($"public partial class C {{ static int P = {trim}.Length; }}")
            .WithAdditionalSource("Other.cs", otherSource)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.StartsWith("7:InspectTextLength::Run:", outcome.OriginalOutput);
        var generated = (await outcome.Document.GetSyntaxRootAsync())!
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Select(method => method.Identifier.ValueText).ToArray();
        Assert.Single(generated);
        Assert.NotEqual("InspectTextLength", generated[0]);
        Assert.Equal(otherSource, await outcome.GetTextAsync("Other.cs"));
        var compilation = (await outcome.Document.Project.GetCompilationAsync())!;
        Assert.Empty(compilation.GetDiagnostics().Where(
            item => item.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning));
    }

    [Theory]
    [InlineData("class Base { protected static int InspectTextLength(string text) => 7; }", "Base", "static int P = \" a \".Trim().Length;", "InspectTextLength")]
    [InlineData("class Base<T> { protected static int InspectTextLength(string text) => 7; }", "Base<int>", "static int P { get; } = \" a \".Trim().Length;", "InspectTextLength")]
    [InlineData("class Base { protected static bool InspectTextEquals(string text) => false; }", "Base", "static bool P = \" a \".Trim() == \"a\";", "InspectTextEquals")]
    public async Task InheritedNamesDoNotLeaveInitializerWarningWithoutAction(string prefix, string baseType, string member, string inheritedName)
    {
        var trim = TestSpan.Create("\" a \".Trim()");
        var source = (prefix + " class C : " + baseType + " { " + member + " }").Mark(trim);

        var outcome = await Fixes.Spans()
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var derivedMethods = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "C")
            .Members.OfType<MethodDeclarationSyntax>()
            .Select(method => method.Identifier.ValueText)
            .ToArray();
        Assert.Single(derivedMethods);
        Assert.NotEqual(inheritedName, derivedMethods[0]);
        var compilation = (await outcome.Document.Project.GetCompilationAsync())!;
        Assert.Empty(compilation.GetDiagnostics().Where(
            item => item.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning));
    }
}
