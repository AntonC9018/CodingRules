using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class PipelineReviewRegressionTests
{
    private const string Prelude = "using System;using System.Linq;using System.Runtime.CompilerServices;class C{static int F(int x)=>x;";

    [Theory]
    [InlineData("new Box(new[]{1}.Select(x=>F(F(F(x)))+1)).Text")]
    [InlineData("new Box(new[]{1}.Select(x=>{var a=F(x);var b=F(a);return b;})).Text")]
    [InlineData("new Box(new[]{1}.ToDictionary(x=>x)).Text")]
    [InlineData("Inspect(new[]{1}.ToDictionary(x=>x,x=>x))")]
    [InlineData("Inspect(new[]{1}.ToDictionary(x=>x))")]
    [InlineData("Inspect(new[]{1}.Select(x=>F(F(F(x)))+1))")]
    public async Task EnclosingConstructorAndMethodCallerTextSitesAreOmitted(string expression)
    {
        var source = Prelude + "sealed class Box{public string Text;public Box(object value,[CallerArgumentExpression(\"value\")]string text=\"\"){Text=text;}}"
            + "static string Inspect(object value,[CallerArgumentExpression(\"value\")]string text=\"\")=>text;public static string Run()=>" + expression + ";}";
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview).WithSource(source).RunAsync();
    }

    [Theory]
    [InlineData("return Line().ToString();")]
    [InlineData("return new Box().Line.ToString();")]
    public async Task LaterCallerLinesBeyondTheSelectedRootAreOmitted(string completion)
    {
        var source = Prelude + "static int Line([CallerLineNumber]int line=0)=>line;sealed class Box{public int Line;public Box([CallerLineNumber]int line=0){Line=line;}}"
            + "public static string Run(){\nvar p=new[]{1}.Select(x=>F(F(F(x)))+1);\n" + completion + "\n}}";
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview).WithSource(source).ExpectOutput("3").RunAsync();
    }

    [Theory]
    [InlineData("new Box{Value=F(F(x))}", "sealed class Box{public required int Value{get;set;}}")]
    [InlineData("new Box{Value=F(F(x))}", "class Base{public required int Value{get;set;}}sealed class Box:Base{}")]
    public async Task RequiredMemberAggregateIsAnIndividualSilentOmission(string expression, string members)
    {
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview)
            .WithSource(Prelude + members + "public static string Run()=>new[]{1}.Select(x=>" + expression + ").Single().Value.ToString();}")
            .ExpectOutput("1")
            .RunAsync();
    }

    [Theory]
    [InlineData("return Use(new[]{1}.ToDictionary(x=>x)).ToString();", "static int Use(object value)=>1;")]
    [InlineData("var p=new[]{new{Id=1}}.ToDictionary(x=>x.Id);return p.Single().Value.Id.ToString();", "")]
    [InlineData("var p=new[]{new{Id=1}}.ToLookup(x=>x.Id);return p.Single().Single().Id.ToString();", "")]
    public async Task NestedAndAnonymousMaterializersHaveSavedSafeActions(string body, string members)
    {
        await FixSafely(
            Prelude + members + "public static string Run(){" + body + "}}",
            PipelineAnalyzer.SelectorsRule,
            PipelineCodeFixProvider.SelectorsKey);
    }

    [Theory]
    [InlineData("var p=new[]{1}.Select(@event=>{var a=F(@event);var b=F(a);return b;});return p.Single().ToString();", "")]
    [InlineData("Action outer=()=>new[]{1}.Select(x=>{var a=F(x);var b=F(a);return b;});outer();return \"ok\";", "")]
    [InlineData("new C();return \"ok\";", "C()=>new[]{1}.Select(x=>{var a=F(x);var b=F(a);return b;});")]
    public async Task BlockLambdasInEscapedAndVoidContextsAreAccepted(string body, string members)
    {
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview)
            .WithSource(Prelude + members + "public static string Run(){" + body + "}}")
            .RunAsync();
    }

    [Theory]
    [InlineData(PipelineCodeFixProvider.ExtractKey)]
    [InlineData(PipelineCodeFixProvider.BlockKey)]
    public async Task InitializerFixDoesNotFormatUnrelatedCallerText(string key)
    {
        var outcome = await FixSafely(
            Prelude + "static object p=new[]{1}.Select(x=>F(F(F(x)))+1);static string Inspect(int value,[CallerArgumentExpression(\"value\")]string text=\"\")=>text;public static string Run()=>Inspect(1+2);}",
            PipelineAnalyzer.ProjectionRule,
            key);
        Assert.Equal("1+2", outcome.OriginalOutput);
        Assert.Contains("Run()=>Inspect(1+2)", outcome.Text);
    }

    [Theory]
    [InlineData(PipelineCodeFixProvider.ExtractKey)]
    [InlineData(PipelineCodeFixProvider.BlockKey)]
    public async Task ExplicitOriginalCallerDefaultsPermitStageActions(string key)
    {
        await FixSafely(
            Prelude + "sealed class Box{public string Text;public Box(object value,[CallerArgumentExpression(\"value\")]string text=\"\"){Text=text;}}static int Line([CallerLineNumber]int line=0)=>line;public static string Run(){\nvar box=new Box(new[]{1}.Select(x=>F(F(F(x)))+1),text:\"original\");\nreturn box.Text+Line(line:3);\n}}",
            PipelineAnalyzer.ProjectionRule,
            key);
    }

    [Fact]
    public async Task EarlierCallerLineDoesNotExcludeAnUnaffectedStage()
    {
        await FixSafely(
            Prelude + "static int Line([CallerLineNumber]int line=0)=>line;public static string Run(){\nvar line=Line();\nvar p=new[]{1}.Select(x=>F(F(F(x)))+1);\nreturn line.ToString();\n}}",
            PipelineAnalyzer.ProjectionRule,
            PipelineCodeFixProvider.ExtractKey);
    }

    private static async Task<TestOutcome> FixSafely(string source, DiagnosticDescriptor rule, string key)
    {
        return await Fixes.Pipelines()
            .WithSource(source)
            .Fix(rule, key).OnSingle()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
