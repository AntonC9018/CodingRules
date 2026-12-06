using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionRegressionTests
{
    [Fact]
    public async Task MixedPredicateExtractionHasNoMutableDecisionScratch()
    {
        var condition = TestSpan.Create("(a || b) && (c || d)");
        var outcome = await Fixes.InlineConditions()
            .WithSource("class C { bool M(bool a,bool b,bool c,bool d) { return " + condition + "; } }")
            .ExpectDiagnostic(InlineConditionAnalyzer.MixedRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.MixedRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.MixedRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles()
            .RunAsync();

        Assert.DoesNotContain("bool conditionResult;", outcome.Text);
        Assert.DoesNotContain("else", outcome.Text);
    }

    [Fact]
    public async Task BuiltInNegationUsesDirectGuardsAndInverseEquality()
    {
        var condition = TestSpan.Create("effects && ready && exit != Exit.Success && exit != Exit.Cancelled");
        var outcome = await Fixes.InlineConditions()
            .WithSource("class C { enum Exit { Success, Cancelled, Other } bool M(bool effects, bool ready, Exit exit) { return " + condition + "; } }")
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.ExcessRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles()
            .RunAsync();

        Assert.Contains("if (!effects)", outcome.Text);
        Assert.Contains("if (!ready)", outcome.Text);
        Assert.Contains("if (exit == Exit.Success)", outcome.Text);
        Assert.Contains("if (exit == Exit.Cancelled)", outcome.Text);
        Assert.DoesNotContain("!(", outcome.Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public async Task MixedPredicateKeepsEveryOutcomeAndLazyCallTrace(int bits)
    {
        var condition = TestSpan.Create("(Read(0) || Read(1)) && (Read(2) || Read(3))");
        var source = "public class C { static string trace=\"\"; static bool Read(int bit) { trace += bit; return (" + bits
            + " & (1 << bit)) != 0; } static bool Match() { return " + condition
            + "; } public static string Run() { var value=Match(); return trace + value; } }";
        var outcome = await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectDiagnostic(InlineConditionAnalyzer.MixedRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.MixedRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.MixedRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();

        Assert.DoesNotContain("bool conditionResult;", outcome.Text);
    }

    [Theory]
    [InlineData("(A() && int.Parse(\"bad\") > 0) == true", false)]
    [InlineData("(A() && int.Parse(\"1\") > 0) == false", false)]
    [InlineData("(A() || int.Parse(\"bad\") > 0) == true", true)]
    [InlineData("(A() && int.Parse(\"1\") > 0) == true", true)]
    [InlineData("(A() ? int.Parse(\"bad\") : 0) > 0", false)]
    [InlineData("(A() ? int.Parse(\"1\") : 0) > 0", true)]
    public async Task NestedLazyProducerPreservesRuntimeAfterSaving(string condition, bool a)
    {
        var conditionSpan = TestSpan.Create(condition);
        var source = "public class C { static string trace = \"\"; static bool A() { trace += \"A\"; return "
            + a.ToString().ToLowerInvariant() + "; } public static string Run() { bool result = " + conditionSpan
            + "; return trace + result; } }";
        await AssertSavedFix(source, InlineConditionAnalyzer.OperationsRule, conditionSpan, InlineConditionCodeFixProvider.ExtractKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedCheckedMutationWithoutAFixIsNotReported(bool reached)
    {
        var source = "public class C { public static string Run() { int n=int.MaxValue; bool a="
            + reached.ToString().ToLowerInvariant()
            + "; try { checked { bool result = (a && ++n > 0) == true; return result.ToString() + n; } } catch(System.OverflowException) { return \"overflow\"; } } }";
        // Extraction cannot move the write and expansion never introduces a result
        // variable, so the analyzer reports nothing it could not fix.
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("items[int.Parse(Read())] > 0")]
    [InlineData("items[0, int.Parse(Read())] > 0")]
    public async Task ElementProducerIsLinearAndKeepsReceiverBeforeIndices(string condition)
    {
        var array = condition.Contains("[0,") ? "new int[,] {{1}}" : "new [] {1}";
        var type = condition.Contains("[0,") ? "int[,]" : "int[]";
        var conditionSpan = TestSpan.Create(condition.Replace("items", "Items()"));
        var source = "public class C { static string trace = \"\"; static " + type + " Items() { trace += \"receiver\"; return "
            + array + "; } static string Read() { trace += \"index\"; return \"0\"; } public static string Run() { bool result = "
            + conditionSpan + "; return trace + result; } }";
        await AssertSavedFix(source, InlineConditionAnalyzer.OperationsRule, conditionSpan, InlineConditionCodeFixProvider.ExtractKey);
    }

    [Theory]
    [InlineData("int.TryParse(\"1\", out var n) && int.Parse(\"2\") > n", "n.ToString()")]
    [InlineData("text is not null && a && b && text.Length > 0", "text")]
    public async Task FlowExpansionLowersTheWholeSelectedRoot(string condition, string outcome)
    {
        var conditionSpan = TestSpan.Create(condition);
        var source = "public class C { public static string Run() { string? text=\"x\"; bool a=true,b=false; if ("
            + conditionSpan + ") return " + outcome + "; return \"none\"; } }";
        var rule = condition.Contains("int.TryParse", StringComparison.Ordinal)
            ? InlineConditionAnalyzer.OperationsRule
            : InlineConditionAnalyzer.ExcessRule;
        await AssertSavedFix(source, rule, conditionSpan, InlineConditionCodeFixProvider.ExpandKey);
    }

    [Fact]
    public async Task NestedArgumentCannotUseAnOuterNullableFlowPlan()
    {
        const string source = "class C { static bool Use(bool value)=>value; string M(string? text) { if (text is not null && Use(text.Length > 0 && true && true)) return text; return \"none\"; } }";
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("static bool Flag = Use(A() && B() && D());", "Flag")]
    [InlineData("static bool P { get; } = Use(A() && B() && D());", "P")]
    [InlineData("bool Flag = Use(A() && B() && D());", "new C().Flag")]
    [InlineData("bool P { get; } = Use(A() && B() && D());", "new C().P")]
    public async Task NestedMemberInitializationOffersWorkingHelper(string member, string read)
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = "public class C { static string trace=\"\"; static bool A() { trace+=\"A\"; return true; } static bool B() { trace+=\"B\"; return false; } static bool D() { trace+=\"D\"; return true; } static bool Use(bool value) { trace+=\"Use\"; return value; } "
            + member.Mark(condition) + " public static string Run() { bool result=" + read + "; return trace + result; } }";
        await AssertSavedFix(source, InlineConditionAnalyzer.ExcessRule, condition, InlineConditionCodeFixProvider.ExtractKey);
    }

    [Theory]
    [InlineData("C() => Use(A() && B() && D());")]
    [InlineData("~C() => Use(A() && B() && D());")]
    public async Task ConstructorAndDestructorArrowsBecomeBlocks(string member)
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = "public class C { static bool A()=>true; static bool B()=>true; static bool D()=>true; static void Use(bool value) { } "
            + member.Mark(condition) + " public static string Run() { var value=new C(); return \"ok\"; } }";
        var outcome = await AssertSavedFix(source, InlineConditionAnalyzer.ExcessRule, condition, InlineConditionCodeFixProvider.ExtractKey);
        Assert.DoesNotContain(member, outcome.Text);
    }

    [Theory]
    [InlineData("items[int.Parse(\"0\")] > 0", InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData("(a ? int.Parse(\"1\") : 0) > 0", InlineConditionCodeFixProvider.ExtractKey)]
    [InlineData("A() && B() && D()", InlineConditionCodeFixProvider.ExtractKey)]
    public async Task FixAllMakesBoundedProgressAndIsIdempotent(string condition, string key)
    {
        var conditionSpan = TestSpan.Create(condition);
        var isArrowCtor = key == InlineConditionCodeFixProvider.ExtractKey && condition.StartsWith("A()");
        var rule = isArrowCtor ? InlineConditionAnalyzer.ExcessRule : InlineConditionAnalyzer.OperationsRule;
        var source = isArrowCtor
            ? "class C { static bool A()=>true; static bool B()=>true; static bool D()=>true; static void Use(bool value) { } C()=>Use(" + conditionSpan + "); }"
            : "class C { void M() { var items=new[]{1}; bool a=true; bool result=" + conditionSpan + "; } }";

        await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectDiagnostic(rule, conditionSpan)
            .Fix(rule, key).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task FixingProducerRetainsAnUnrelatedRootAndReturnWarning()
    {
        var producer = TestSpan.Create("int.Parse(\"1\")>0");
        var condition = TestSpan.Create("a && b && c && d");
        var ternary = TestSpan.Create("a ? 2 : 3");
        await Fixes.InlineConditions()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource($$"""
                class C
                {
                    int M(bool a, bool b, bool c, bool d)
                    {
                        bool parsed = {{producer}};
                        if ({{condition}}) return 1;
                        return {{ternary}};
                    }
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, producer)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, ternary)
            .ExpectFixes(InlineConditionAnalyzer.OperationsRule, producer, InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).On(producer)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, ternary)
            .RunAsync();
    }

    [Theory]
    [InlineData("(text ?? int.Parse(\"1\").ToString()) == \"1\"")]
    [InlineData("(text?.Replace(\"x\", \"y\")) == \"y\"")]
    public async Task UnsupportedLazyProducerShapeIsOmittedIndividually(string condition)
    {
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource("class C { bool M(string? text)=>" + condition + "; }")
            .RunAsync();
    }

    private static async Task<TestOutcome> AssertSavedFix(
        string source,
        DiagnosticDescriptor rule,
        TestSpan span,
        string key)
    {
        return await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectDiagnostic(rule, span)
            .ExpectFixes(rule, span, key)
            .Fix(rule, key).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
