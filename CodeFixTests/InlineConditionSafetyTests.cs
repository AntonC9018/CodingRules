using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionSafetyTests
{
    [Theory]
    [InlineData("string? text = \"x\";", "text")]
    [InlineData("string? Text { get; set; } = \"x\";", "Text")]
    public async Task NullableMemberNarrowingUsesFlowPreservingExpansion(string declaration, string name)
    {
        var condition = TestSpan.Create($"{name} is not null && a && b && {name}.Length > 0");
        var source = "class C { " + declaration + " void M(bool a, bool b) { if (" + condition
            + ") { System.Console.WriteLine(" + name + ".Length); } } }";
        await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectFixes(InlineConditionAnalyzer.ExcessRule, condition, InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExpandKey).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("false && A() && B()")]
    [InlineData("true || A() || B()")]
    public async Task ConstantShortCircuitDoesNotAddUnreachableCodeWarnings(string condition)
    {
        var conditionSpan = TestSpan.Create(condition);
        var test = Fixes.InlineConditions()
            .WithSource("class C { static bool A()=>true; static bool B()=>true; static bool M()=>" + conditionSpan + "; }")
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, conditionSpan)
            .ExpectFixes(
                InlineConditionAnalyzer.ExcessRule,
                conditionSpan,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey);

        var original = await test.RunAsync();
        var originalCompilation = await original.Document.Project.GetCompilationAsync();
        var before = originalCompilation!.GetDiagnostics().Select(diagnostic => diagnostic.Id).ToArray();

        foreach (var key in new[] { InlineConditionCodeFixProvider.ExtractKey, InlineConditionCodeFixProvider.ExpandKey })
        {
            var outcome = await test
                .Fix(InlineConditionAnalyzer.ExcessRule, key).On(conditionSpan)
                .RunAsync();
            var changedCompilation = await outcome.Document.Project.GetCompilationAsync();
            Assert.Equal(before, changedCompilation!.GetDiagnostics().Select(diagnostic => diagnostic.Id));
        }
    }

    [Fact]
    public async Task LeftOperandReadRemainsBeforeLaterProducerMutation()
    {
        var condition = TestSpan.Create("x > int.Parse(Read())");
        var source = "public class C { public static string Run() { int x = 2; string Read() { x = 0; return \"1\"; } bool result = "
            + condition + "; return result.ToString() + x; } }";
        var outcome = await ExtractSingle(source, InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectSameOutput()
            .RunAsync();
        Assert.Equal("True0", outcome.OriginalOutput);
    }

    [Fact]
    public async Task PartialMemberHelperNameCannotShadowExistingMember()
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = "partial class C { static bool A()=>true; static bool B()=>true; static bool D()=>true; static bool Flag = "
            + condition + "; } partial class C { static bool TODO_CONDITION()=>false; }";
        var outcome = await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectNoDiagnostics()
            .RunAsync();
        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var helperNames = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Select(method => method.Identifier.ValueText)
            .ToArray();
        Assert.Equal(5, helperNames.Length);
        Assert.Equal(5, helperNames.Distinct().Count());
    }

    [Fact]
    public async Task SwitchSectionInitializerRetainsFollowingLocalReferences()
    {
        var condition = TestSpan.Create("a && b && c && d");
        var source = "class C { void M(int mode, bool a, bool b, bool c, bool d) { switch(mode) { case 1: var ok = "
            + condition + "; System.Console.WriteLine(ok); break; case 2: break; } } }";
        await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task ExplicitCallerArgumentsRemainSupported()
    {
        var condition = TestSpan.Create("A(42) && A(43) && A(44)");
        var test = Fixes.InlineConditions()
            .WithSource("class C { static bool A([System.Runtime.CompilerServices.CallerLineNumber] int line = 0)=>true; bool M()=>" + condition + "; }")
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.ExcessRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey);

        await test.Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExtractKey).On(condition).ExpectCompiles().RunAsync();
        await test.Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExpandKey).On(condition).ExpectCompiles().RunAsync();
    }

    [Fact]
    public async Task ParamsExpansionIsOmittedWhileSameSiteHelperRemainsSafe()
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = $$"""
            public class C
            {
                static string trace = "";
                static bool A() { trace += "A"; return true; }
                static bool B() { trace += "B"; return true; }
                static bool D() { trace += "D"; return true; }
                static void Use(params bool[] values) { trace += ":" + string.Join(",", values); }
                public static string Run()
                {
                    trace = "";
                    Use({{condition}}, A());
                    return trace;
                }
            }
            """;
        await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task VoidArrowArgumentConvertsToBlockWithoutChangingCall()
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = "class C { static bool A()=>true; static bool B()=>true; static bool D()=>true; static void Use(bool x) { } void M()=>Use("
            + condition + "); }";
        var outcome = await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition).RunAsync();
        Assert.DoesNotContain("return Use", outcome.Text);
    }

    [Fact]
    public async Task TopLevelStatementKeepsLocalFunctionBinding()
    {
        var program = Projects.CSharp12.WithCompilationOptions(
            options => options.WithOutputKind(OutputKind.ConsoleApplication));
        var condition = TestSpan.Create("A() && B() && D()");
        var source = "bool A()=>true; bool B()=>true; bool D()=>true; if(" + condition + ") System.Console.WriteLine(\"work\");";
        await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition, program)
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task UncheckedHelperOverridesProjectOverflowChecking()
    {
        var project = Projects.CSharp12.WithCompilationOptions(
            options => options.WithOverflowChecks(true));
        var condition = TestSpan.Create("value+1>0 && a && b && value != 0");
        var source = "public class C { public static string Run() { int value=int.MaxValue; bool a=true,b=true; unchecked { if("
            + condition + ") return \"true\"; } return \"false\"; } }";
        await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition, project)
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task HostCommentIsPreservedExactlyOnce()
    {
        var condition = TestSpan.Create("a && b && c && d");
        var source = "class C { void M(bool a, bool b, bool c, bool d) {\n// Keep the explanation.\nif(" + condition + ") { }\n} }";
        var outcome = await ExtractSingle(source, InlineConditionAnalyzer.ExcessRule, condition).RunAsync();
        Assert.Single(Regex.Matches(outcome.Text, "Keep the explanation"));
    }

    private static CodeFixChain<DefaultVerifier> ExtractSingle(
        string source,
        DiagnosticDescriptor rule,
        TestSpan condition,
        RoslynTestProject? project = null)
    {
        return Fixes.For<InlineConditionAnalyzer, InlineConditionCodeFixProvider>(project ?? Projects.CSharp12)
            .WithSource(source)
            .ExpectDiagnostic(rule, condition)
            .ExpectFixes(rule, condition, InlineConditionCodeFixProvider.ExtractKey)
            .Fix(rule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles();
    }
}
