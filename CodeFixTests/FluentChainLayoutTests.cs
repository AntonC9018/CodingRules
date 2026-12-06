using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class FluentChainLayoutTests
{
    [Fact]
    public async Task AcceptsTwoCallsOnlyWithinNinetyColumns()
    {
        await Analyzers.For<FluentChainLayoutAnalyzer>(Projects.Preview)
            .WithSource("class C { C Next()=>this; C M(C x)=>x.Next().Next(); }")
            .RunAsync();

        await Analyzers.For<FluentChainLayoutAnalyzer>(Projects.Preview)
            .WithSource("class C { C Next()=>this; C M(C x)=>" + new string(' ', 65) + "x.Next().Next(); }")
            .ExpectDiagnostic(FluentChainLayoutAnalyzer.Rule)
            .RunAsync();

        await Analyzers.For<FluentChainLayoutAnalyzer>(Projects.Preview)
            .WithSource("class C { C Next()=>this; C M(C x)=>x.Next().Next().Next(); }")
            .ExpectDiagnosticCount(FluentChainLayoutAnalyzer.Rule, 2)
            .RunAsync();
    }

    [Theory]
    [InlineData("((C)Get().Next()).Next()")]
    [InlineData("(Get().Next()).Next()")]
    [InlineData("Get().AsArray()[0].Next()")]
    [InlineData("Get().Next()!.Next()")]
    [InlineData("checked(Get().Next()).Next()")]
    public async Task ReceiverWrappersDoNotHideCallsInLongChains(string expression)
    {
        var source = $$"""
            class C
            {
                static C Get() => new();
                C Next() => this;
                C[] AsArray() => new[] { this };
                C M() => {{expression}};
            }
            """;

        await Fixes.For<FluentChainLayoutAnalyzer, FluentChainLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnosticCount(FluentChainLayoutAnalyzer.Rule, 2)
            .Fix(FluentChainLayoutAnalyzer.Rule).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("using System.Linq; class C { int[] M(int[] values) => values.Where(x => x > 0).ToArray(); }", 1)]
    [InlineData("using System.Linq; class C { int[] M(int[] values) => values.Where(x => x > 0).Select(x => x + 1).ToArray(); }", 2)]
    [InlineData("using System.Linq; class C { int[] M(int[] values) => values.Where(x => x > 0)\n    .ToArray(); }", 0)]
    [InlineData("using System.Linq; class C { int[] M(int[] values) => values.ToArray(); }", 0)]
    [InlineData("class C { C Next()=>this; C M(C c) => c.Next()?.Next(); }", 0)]
    [InlineData("class C { C Next()=>this; C M(C c) => c?.Next().Next(); }", 0)]
    [InlineData("class C { static object Get()=>new C(); C Next()=>this; C M() => ((C)Get()).Next(); }", 0)]
    [InlineData("class C { static C[] Get()=>new C[1]; C Next()=>this; C M() => Get()[0].Next(); }", 0)]
    public async Task CountsOnlyCallsAfterTheFirst(string source, int count)
    {
        await Analyzers.For<FluentChainLayoutAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnosticCount(FluentChainLayoutAnalyzer.Rule, count)
            .RunAsync();
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task SavedChainsPreserveRuntimeAndConverge(string newline)
    {
        var source = "using System.Linq;\nclass C { public static string Run() => new[] {1,2,3}.Where(x => x > 1).Select(x => x * 2).Sum().ToString(); }"
            .Replace("\n", newline);

        var outcome = await Fixes.For<FluentChainLayoutAnalyzer, FluentChainLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .Fix(FluentChainLayoutAnalyzer.Rule).OnEach()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        var text = outcome.Text;
        Assert.Contains(newline + "    .Select", text);
        Assert.Contains(newline + "    .Sum", text);
        if (newline == "\n")
        {
            Assert.DoesNotContain("\r", text);
        }
        else
        {
            Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        }
    }

    [Fact]
    public async Task CallerArgumentTextRemainsObservableAndHasNoAutomaticFix()
    {
        var dot1 = TestSpan.Create(".");
        var dot2 = TestSpan.Create(".");
        var source = $$"""
            using System.Runtime.CompilerServices;
            class C
            {
                static C Next() => new();
                static string Observe(C value, [CallerArgumentExpression("value")] string text = "") => text;
                public static string Run() => Observe(Next(){{dot1}}ToString(){{dot2}}Trim() is null ? new() : new());
            }
            """;

        await Fixes.For<FluentChainLayoutAnalyzer, FluentChainLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(FluentChainLayoutAnalyzer.Rule, dot1)
            .ExpectDiagnostic(FluentChainLayoutAnalyzer.Rule, dot2)
            .ExpectFixes(FluentChainLayoutAnalyzer.Rule, dot1)
            .ExpectFixes(FluentChainLayoutAnalyzer.Rule, dot2)
            .RunAsync();
    }

    [Fact]
    public async Task CommentsKeepTheirAttachment()
    {
        var dot1 = TestSpan.Create(".");
        var dot2 = TestSpan.Create(".");
        var source = $"class C {{ C Next()=>this; C M(C c)=>c.Next() /* keep */ {dot1}Next(){dot2}Next(); }}";

        await Fixes.For<FluentChainLayoutAnalyzer, FluentChainLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(FluentChainLayoutAnalyzer.Rule, dot1)
            .ExpectDiagnostic(FluentChainLayoutAnalyzer.Rule, dot2)
            .ExpectFixes(FluentChainLayoutAnalyzer.Rule, dot1)
            .RunAsync();
    }
}
