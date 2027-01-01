using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class PipelineHostSafetyTests
{
    [Theory]
    [InlineData("static object M(int[] xs)=>xs.Select(x=>F(x)+1);")]
    [InlineData("object P=>new[]{1}.Select(x=>F(x)+1);")]
    [InlineData("object P{get{return new[]{1}.Select(x=>F(x)+1);}}")]
    [InlineData("static object M(int[] xs){object Local()=>xs.Select(x=>F(x)+1);return Local();}")]
    [InlineData("static object M(int[] xs){Func<object> outer=()=>xs.Select(x=>F(x)+1);return outer();}")]
    [InlineData("static async System.Threading.Tasks.Task M(int[] xs)=>xs.Select(x=>F(x)+1).ToArray();")]
    [InlineData("static object Value=new[]{1}.Select(x=>F(x)+1);")]
    [InlineData("object Value=new[]{1}.Select(x=>F(x)+1);")]
    [InlineData("object Value{get;}=new[]{1}.Select(x=>F(x)+1);")]
    [InlineData("static object M(int[] xs){foreach(var item in xs.Select(x=>F(x)+1)){}return xs;}")]
    [InlineData("static object M(int[] xs){for(int i=0;xs.Select(x=>F(x)+i).Any();i++){break;}return xs;}")]
    [InlineData("static object M(int[] xs){try{}catch(Exception ex) when(xs.Select(x=>F(x)+ex.HResult).Any()){}return xs;}")]
    [InlineData("static object M(object value)=>value switch{int[] xs when xs.Select(x=>F(x)+1).Any()=>xs,_=>value};")]
    public async Task AllHostsAcceptFormulasAndRetainNestedCallStageInvocation(string member)
    {
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview).WithSource(PipelineSources.Prelude + member + "}").RunAsync();

        var test = Fixes.Pipelines()
            .WithSource(PipelineSources.Prelude + member.Replace("F(x)", "F(F(F(x)))") + "}")
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule)
            .ExpectFixes(
                PipelineAnalyzer.ProjectionRule,
                span: null,
                PipelineCodeFixProvider.ExtractKey,
                PipelineCodeFixProvider.BlockKey);
        var extracted = await ExpectClean(test.Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.ExtractKey).OnSingle());
        var expanded = await ExpectClean(test.Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.BlockKey).OnSingle());
        await AssertRetainsThreeStageChainAsync(extracted.Document);
        await AssertRetainsThreeStageChainAsync(expanded.Document);
    }

    [Theory]
    [InlineData("using System.Linq.Expressions;", "Expression<Func<int[],object>> tree=xs=>xs.Select(x=>F(F(F(x)))+1);", "")]
    [InlineData("", "var p=new[]{1}.AsQueryable().Select(x=>F(F(F(x)))+1);", "")]
    [InlineData("", "var p=new[]{1}.Select(x=>F(F(F(x)))+ /*internal*/ 1);", "")]
    [InlineData("", "var p=new[]{1}.Select(x=>F(Line(x))+1);", "static int Line(int x,[System.Runtime.CompilerServices.CallerLineNumber]int line=0)=>x+line;")]
    [InlineData("", "var p=new[]{1}.Select(async x=>{var a=F(x);var b=F(a);await System.Threading.Tasks.Task.Yield();return b;});", "")]
    [InlineData("", "var p=new[]{1}.Select(x=>new Box{A=F(F(x))});", "class Box{public int A{get;init;}}")]
    [InlineData("", "S value=new();var p=new[]{1}.Select(x=>value.Update(F(x)));", "struct S{int state;public int Update(int x)=>state+=x;}")]
    [InlineData("", "var p=Use(new[]{1}.Select(x=>{var a=F(x);var b=F(a);return b;}));", "static object Use(object value,[System.Runtime.CompilerServices.CallerLineNumber]int line=0)=>value;")]
    [InlineData("", "var p=new[]{1}.Select(x=>{Func<int> nested=()=>Line(x);var a=F(x);var b=F(a);return b+nested();});", "static int Line(int x,[System.Runtime.CompilerServices.CallerLineNumber]int line=0)=>x+line;")]
    public async Task IndividualUnsafeMovesAreSilent(string imports,string body,string members)
    {
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview)
            .WithSource(imports + PipelineSources.Prelude + members + "static void M(){" + body + "}}")
            .RunAsync();
    }

    [Fact]
    public async Task NestedCallsOutsideLambdasUseFrozenCR0300AndExpandedChainIsCompliant()
    {
        const string members = "class C{static int Read(int x)=>x;static int Normalize(int x)=>x;static int Parse(int x)=>x;static void Consume(int x){}";
        var nested = Fixes.StatementOperations()
            .WithAdditionalAnalyzers(new PipelineAnalyzer(), new InlineConditionAnalyzer())
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource(members + "static void M(int input){Consume(Parse(Normalize(Read(input))));}}")
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule);
        await ExpectClean(nested.Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnSingle());
        await ExpectClean(nested.Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).OnSingle());

        await Analyzers.For<PipelineAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfPipelines())
            .WithSource(members + "static void M(int input){var raw=Read(input);var normalized=Normalize(raw);var result=Parse(normalized);Consume(result);}}")
            .RunAsync();
    }

    [Fact]
    public async Task IndexedWholeParameterBridgeIsSimpleAndNestedBridgeKeepsCR0300()
    {
        var nested = TestSpan.Create("Project(Project(x, index), index)");
        var projection = TestSpan.Create($"(x, index) => new Row({nested})");

        await Fixes.Pipelines()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfPipelines())
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static int Project(int x, int index) => x + index;
                    sealed record Row(int Value);
                    static object Simple(int[] xs) => xs.Select((x, index) => Project(x, index));
                    static object Nested(int[] xs) => xs.Select({{projection}});
                }
                """)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.ExtractKey).On(projection)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task NarrowedNullableCapturePreservesItsFlowForBothActions()
    {
        var projection = TestSpan.Create("x => F(F(F(text.Length))) + 1");
        var test = Fixes.Pipelines()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static int F(int x) => x;
                    static object M(int[] xs, string? text)
                    {
                        if (text is null) return xs;
                        return xs.Select({{projection}});
                    }
                }
                """)
            .ExpectDiagnostic(PipelineAnalyzer.ProjectionRule, projection)
            .ExpectFixes(
                PipelineAnalyzer.ProjectionRule,
                projection,
                PipelineCodeFixProvider.ExtractKey,
                PipelineCodeFixProvider.BlockKey);

        await ExpectClean(test.Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.ExtractKey).On(projection));
        await ExpectClean(test.Fix(PipelineAnalyzer.ProjectionRule, PipelineCodeFixProvider.BlockKey).On(projection));
    }

    private static Task<TestOutcome> ExpectClean(CodeFixChain<DefaultVerifier> chain)
    {
        return chain.ExpectCompiles().ExpectNoDiagnostics().RunAsync();
    }

    private static async Task AssertRetainsThreeStageChainAsync(Document document)
    {
        var root = (await document.GetSyntaxRootAsync())!;
        var calls = root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "F" })
            .ToArray();
        Assert.Equal(3, calls.Length);

        var locals = root.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Where(variable => variable.Initializer is not null)
            .ToDictionary(variable => variable.Identifier.ValueText, variable => variable.Initializer!.Value);

        int StageDepth(ExpressionSyntax expression) => expression switch
        {
            InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "F" } } call =>
                1 + StageDepth(Assert.Single(call.ArgumentList.Arguments).Expression),
            IdentifierNameSyntax { Identifier.ValueText: "x" } => 0,
            IdentifierNameSyntax identifier when locals.TryGetValue(identifier.Identifier.ValueText, out var init) =>
                StageDepth(init),
            _ => -100,
        };

        Assert.Equal(3, calls.Max(StageDepth));
    }
}
