using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class DecisionValueCodeFixTests
{
    [Fact]
    public async Task SavedExtractionPreservesLazyCallsAndCapturedState()
    {
        var result = TestSpan.Create("result");
        var outcome = await DecisionValues()
            .WithSource($$"""
                public class C
                {
                    public static string Run()
                    {
                        string trace = "";
                        bool Check() { trace += "check;"; return false; }
                        bool First() { trace += "first;"; return true; }
                        bool Second() { trace += "second;"; return false; }
                        bool {{result}};
                        if (Check()) { result = First(); }
                        else { result = Second(); }
                        return trace + result;
                    }
                }
                """)
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, result)
            .ExpectOutput("check;second;False")
            .ExpectFixes(DecisionValueAnalyzer.Rule, result, DiagnosticIds.DecisionValueFunction)
            .Fix(DecisionValueAnalyzer.Rule).On(result)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("bool TODO_CONDITION()", outcome.Text);
    }

    [Fact]
    public async Task DecisionExtractionUsesEarlyReturnsWithoutElse()
    {
        var result = TestSpan.Create("result");
        var outcome = await DecisionValues()
            .WithSource(
                "class C { static bool M(bool a, bool b) { bool " + result
                + "; if(a) { result=true; } else { if(b) { result=true; } else { result=false; } } return result; } }")
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, result)
            .ExpectFixes(DecisionValueAnalyzer.Rule, result, DiagnosticIds.DecisionValueFunction)
            .Fix(DecisionValueAnalyzer.Rule).On(result)
            .ExpectCompiles()
            .RunAsync();

        Assert.DoesNotContain("else", outcome.Text);
    }

    [Fact]
    public async Task NestedConjunctionExtractionUsesFlatEarlyReturns()
    {
        var result = TestSpan.Create("result");
        var outcome = await DecisionValues()
            .WithSource(
                "class C { static bool M(bool a,bool b) { bool " + result
                + "; if(a) { if(b) {result=true;} else {result=false;} } else {result=false;} return result; } }")
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, result)
            .ExpectFixes(DecisionValueAnalyzer.Rule, result, DiagnosticIds.DecisionValueFunction)
            .Fix(DecisionValueAnalyzer.Rule).On(result)
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains("if (!a)", outcome.Text);
        Assert.DoesNotContain("else", outcome.Text);
        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        Assert.All(
            root.DescendantNodes().OfType<IfStatementSyntax>(),
            decision => Assert.DoesNotContain(
                decision.Statement.DescendantNodes(),
                child => child is IfStatementSyntax));
    }

    [Fact]
    public async Task DecisionExtractionPreservesOverloadedNegation()
    {
        var result = TestSpan.Create("result");
        await DecisionValues()
            .WithSource($$"""
                public struct Flag
                {
                    public static bool operator !(Flag value) => false;
                    public static implicit operator bool(Flag value) => false;
                }
                public class C
                {
                    public static string Run()
                    {
                        bool {{result}};
                        if (!new Flag()) { result = true; }
                        else { result = false; }
                        return result.ToString();
                    }
                }
                """)
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, result)
            .ExpectOutput("False")
            .ExpectFixes(DecisionValueAnalyzer.Rule, result, DiagnosticIds.DecisionValueFunction)
            .Fix(DecisionValueAnalyzer.Rule).On(result)
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("using System.Runtime.CompilerServices; class C { static bool Check([CallerMemberName] string name=\"\") => true; bool M() { bool value; if(Check()) { value=true; } else { value=false; } return value; } }")]
    [InlineData("struct C { bool flag; bool M() { bool value; if(flag) { value=true; } else { value=false; } return value; } }")]
    [InlineData("class C { static bool Check(out int found) { found=1; return true; } int M() { bool value; if(Check(out var found)) { value=true; } else { value=false; } return value ? found : 0; } }")]
    public async Task UnsafeCaptureAndObservableCallerCasesRemainManual(string source)
    {
        var value = TestSpan.Create("value");
        await DecisionValues()
            .WithSource(source.Mark(value))
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, value)
            .ExpectNoFix(DecisionValueAnalyzer.Rule, value)
            .RunAsync();
    }

    [Fact]
    public async Task FixAllReplansCollidingNamesInSavedSource()
    {
        var first = TestSpan.Create("v");
        var second = TestSpan.Create("V");
        var outcome = await DecisionValues()
            .WithSource(
                "class C { static bool M(bool input) { bool " + first
                + "; if(input) { v=true; } else { v=false; } bool " + second
                + "; if(v) { V=false; } else { V=true; } return V; } }")
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, first)
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, second)
            .Fix(DecisionValueAnalyzer.Rule, DiagnosticIds.DecisionValueFunction).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var locals = root.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Select(local => local.Identifier.ValueText)
            .ToArray();
        Assert.Equal(2, locals.Length);
        Assert.Equal(2, locals.Distinct().Count());
    }

    [Fact]
    public async Task ReportsElseAfterExitAndPreservesBranchRuntime()
    {
        var elseKeyword = TestSpan.Create("else");
        var outcome = await Fixes.For<EarlyReturnLayoutAnalyzer, EarlyReturnLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(
                "class C { public static string Run() { if(false) { return \"bad\"; } " + elseKeyword
                + " { return \"good\"; } } }")
            .ExpectDiagnostic(EarlyReturnLayoutAnalyzer.Rule, elseKeyword)
            .ExpectFixes(EarlyReturnLayoutAnalyzer.Rule, elseKeyword, DiagnosticIds.ElseAfterExit)
            .Fix(EarlyReturnLayoutAnalyzer.Rule).On(elseKeyword)
            .ExpectCompiles()
            .ExpectOutput("good")
            .RunAsync();

        Assert.DoesNotContain("else", outcome.Text);
    }

    private static CodeFixTestBuilder<DecisionValueAnalyzer, DecisionValueCodeFixProvider, DefaultVerifier> DecisionValues()
    {
        return Fixes.For<DecisionValueAnalyzer, DecisionValueCodeFixProvider>(Projects.Preview);
    }
}
