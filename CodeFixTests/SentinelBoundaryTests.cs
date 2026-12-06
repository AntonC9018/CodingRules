using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SentinelBoundaryTests
{
    private static readonly RoslynTestProject MetadataProject = CreateMetadataProject();

    [Theory]
    [InlineData("class C : I<string> { public int Find(string value) => value.IndexOf('x'); }")]
    [InlineData("class C : Inherited { int I<string>.Find(string value) => value.IndexOf('x'); }")]
    [InlineData("class C : Base { public override int Find(string value) => value.IndexOf('x'); }")]
    [InlineData("abstract class Owned : Base { public abstract override int Find(string value); } class C : Owned { public override int Find(string value) => value.IndexOf('x'); }")]
    [InlineData("interface Owned { int Find(string value); } class C : I<string>, Owned { public int Find(string value) => value.IndexOf('x'); }")]
    public async Task ActualMetadataContractsImposeSignatures(string source)
    {
        await Analyzers.For<PrimitiveSentinelAnalyzer>(MetadataProject)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("interface I { int Find(string value); } class C : I { public int Find(string value) => value.IndexOf('x'); }")]
    [InlineData("interface I { int Find(string value); } class C : I { int I.Find(string value) => value.IndexOf('x'); }")]
    [InlineData("abstract class Base { public abstract int Find(string value); } class C : Base { public override int Find(string value) => value.IndexOf('x'); }")]
    public async Task SourceOwnedContractsRemainOwned(string source)
    {
        await Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule)
            .RunAsync();
    }

    [Fact]
    public async Task FixedExternalCallbackAndApplicationSelectedGenericResultDiffer()
    {
        var genericCall = TestSpan.Create("Search()");
        var localAccept = TestSpan.Create("Search()");
        var localDelegate = TestSpan.Create("Search()");
        var source = $$"""
            class C
            {
                private static int Search() => "abc".IndexOf('x');
                static void Accept(System.Func<int> callback) { }
                static void Call()
                {
                    External.Fixed(() => Search());
                    External.Generic(() => {{genericCall}});
                    Accept(() => {{localAccept}});
                    System.Func<int> local = () => {{localDelegate}};
                }
            }
            """;

        await ExpectForwardFixes(source, genericCall, localAccept, localDelegate);
    }

    [Fact]
    public async Task NestedInitializersAndCallbacksUseTheirOwnContext()
    {
        var local = TestSpan.Create("Search()");
        var cast = TestSpan.Create("Search()");
        var accept = TestSpan.Create("Search()");
        var generic = TestSpan.Create("Search()");
        var control = TestSpan.Create("Search()");
        var source = $$"""
            class C
            {
                private static int Search() => "abc".IndexOf('x');
                static void Accept(System.Func<int> callback) { }
                static void Call()
                {
                    External.Fixed((() =>
                    {
                        System.Func<int> local = () => {{local}};
                        System.Func<int> cast = (System.Func<int>)(() => {{cast}});
                        Accept(() => {{accept}});
                        External.Fixed(() => Search());
                        External.Generic(() => {{generic}});
                        return Search();
                    }));
                    System.Func<int> control = () => {{control}};
                }
            }
            """;

        await ExpectForwardFixes(source, local, cast, accept, generic, control);
    }

    [Fact]
    public async Task SharedHelperGraphHasBoundedWorkAndKeepsEveryForwardingSite()
    {
        var source = new StringBuilder("class C { private static int F0(string text, bool branch) => text.IndexOf('x'); ");
        for (var index = 1; index < 20; index++)
        {
            source.Append($"private static int F{index}(string text, bool branch) {{ if (branch) return F{index - 1}(text, branch); return F{index - 1}(text, branch); }} ");
        }

        source.Append('}');
        var original = await Fixes.Sentinels()
            .WithSource(source.ToString())
            .ExpectDiagnosticCount(PrimitiveSentinelAnalyzer.ForwardRule, 38)
            .RunAsync();

        var model = (await original.Document.GetSemanticModelAsync())!;
        var root = (await original.Document.GetSyntaxRootAsync())!;

        // Inspect the existing work budget, rather than asserting elapsed time
        // or adding an analyzer counter solely for this regression.
        var assembly = typeof(PrimitiveSentinelAnalyzer).Assembly;
        var hostType = assembly.GetType("CodingRules.SentinelHost")!;
        var summariesType = assembly.GetType("CodingRules.SentinelSummaries")!;
        var contextType = summariesType.GetNestedType("WalkContext", BindingFlags.NonPublic)!;
        var context = Activator.CreateInstance(contextType, true)!;
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Last();
        var host = hostType.GetMethod("Create")!.Invoke(null, [method, model, CancellationToken.None]);
        var summaries = Activator.CreateInstance(summariesType, [model.Compilation])!;
        summariesType.GetMethod("Walk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(summaries, [host, model, context, 0, CancellationToken.None]);
        var work = (int)contextType.GetField("Work")!.GetValue(context)!;
        Assert.InRange(work, 1, root.DescendantNodesAndSelf().Count());
        Assert.Equal(0, contextType.GetField("Truncations")!.GetValue(context));
        Assert.Equal(20, ((IDictionary)contextType.GetField("Completed")!.GetValue(context)!).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DepthAndCycleUnknownsDoNotDependOnRootOrder(bool reverse)
    {
        var members = new List<string> { "private static int F0(string text) => text.IndexOf('x');" };
        for (var index = 1; index <= 33; index++)
        {
            members.Add($"private static int F{index}(string text) => F{index - 1}(text);");
        }

        members.Add("private static int CachedFirst(string text, bool branch) { if (branch) return F0(text); return F33(text); }");
        members.Add("private static int CycleA(string text) => CycleB(text); private static int CycleB(string text) => CycleA(text);");
        members.Add("public static int Shallow(string text) => F0(text);");
        if (reverse)
        {
            members.Reverse();
        }

        var original = await Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview)
            .WithSource("class C { " + string.Join(" ", members) + " }")
            .ExpectDiagnosticCount(PrimitiveSentinelAnalyzer.ApiRule, 1)
            .ExpectDiagnosticCount(PrimitiveSentinelAnalyzer.ForwardRule, 31)
            .RunAsync();

        var root = (await original.Document.GetSyntaxRootAsync())!;
        foreach (var method in root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText is "F32" or "F33" or "CachedFirst" or "CycleA" or "CycleB"))
        {
            Assert.DoesNotContain(original.Diagnostics, item => method.Span.Contains(item.Location.SourceSpan));
        }
    }

    [Fact]
    public async Task NodeLimitAppliesAcrossCalleeBodies()
    {
        var source = new StringBuilder("class C { private static int F0(string text) => text.IndexOf('x'); ");
        for (var index = 1; index <= 10; index++)
        {
            source.Append($"private static int F{index}(string text) {{ ");
            for (var local = 0; local < 100; local++)
            {
                source.Append($"int local{local} = {local}; System.Console.WriteLine(local{local}); ");
            }

            source.Append($"return F{index - 1}(text); }} ");
        }

        source.Append("public static int Deep(string text) => F10(text); }");
        var outcome = await Fixes.Sentinels()
            .WithSource(source.ToString())
            .ExpectCompiles()
            .RunAsync();

        Assert.NotEmpty(outcome.Diagnostics);
        Assert.DoesNotContain(outcome.Diagnostics, item => item.Id == DiagnosticIds.PrimitiveSentinelReturn);
    }

    [Theory]
    [InlineData("public int Search(string[] values, string target) { for (var i = 0; i < values.Length; i++) if (values[i] == target) return i; return -1; }", true)]
    [InlineData("public int Search(string target) { string[] values = new[] { target }; for (var i = 0; i < values.Length; i++) if (values[i] == target) return i; return -1; }", true)]
    [InlineData("string[] values = new string[1]; public int Search(string target) { for (var i = 0; i < values.Length; i++) if (values[i] == target) return i; return -1; }", false)]
    [InlineData("public int Search(string[] values, string target) { for (var i = 0; i < values.Length; i++) if ((values = new string[1])[i] == target) return i; return -1; }", false)]
    [InlineData("static bool Predicate(ref int i) => true; public int Search(string[] values, string target) { for (var i = 0; i < values.Length; i++) if (values[i] == target && Predicate(ref i)) return i; return -1; }", false)]
    [InlineData("class Values { public int Length => 1; public string this[int i] => \"x\"; } public int Search(string target) { var values = new Values(); for (var i = 0; i < values.Length; i++) if (values[i] == target) return i; return -1; }", false)]
    [InlineData("public int Search(string[] values, string target) { for (var i = 0; i < values.Length; i += 1) if (values[i] == target) return i; return -1; }", false)]
    public async Task SourceLoopRequiresStableBuiltInArrayAndCounter(string member, bool report)
    {
        await Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview)
            .WithSource("class C { " + member + " }")
            .ExpectDiagnosticCount(PrimitiveSentinelAnalyzer.ApiRule, report ? 1 : 0)
            .RunAsync();
    }

    [Theory]
    [InlineData("#pragma warning disable CR0600\npublic int First(string text) => text.IndexOf('x');\n#pragma warning restore CR0600\npublic int Next(string text) => text.IndexOf('x');", "CR0600")]
    [InlineData("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Readability\", \"CR0600\")] public int First(string text) => text.IndexOf('x'); public int Next(string text) => text.IndexOf('x');", "CR0600")]
    [InlineData("#pragma warning disable CR0601\nprivate int First() => Helper();\n#pragma warning restore CR0601\nprivate int Next() => Helper();", "CR0601")]
    [InlineData("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Readability\", \"CR0601\")] private int First() => Helper(); private int Next() => Helper();", "CR0601")]
    public async Task SuppressionKeepsNeighborsEnabled(string members, string id)
    {
        await Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview)
            .WithSource("class C { private int Helper() => \"abc\".IndexOf('x');\n" + members + "\n}")
            .ExpectDiagnostic(id)
            .RunAsync();
    }

    [Theory]
    [InlineData("// <auto-generated/>\nclass C { public int Find() => \"abc\".IndexOf('x'); }")]
    [InlineData("[System.CodeDom.Compiler.GeneratedCode(\"test\",\"1\")] class C { public int Find() => \"abc\".IndexOf('x'); }")]
    [InlineData("class C { [System.CodeDom.Compiler.GeneratedCode(\"test\",\"1\")] private int Helper() => \"abc\".IndexOf('x'); private int Forward() => Helper(); }")]
    public async Task GeneratedContractsAreNotInferred(string source)
    {
        await Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task CancellationAndConcurrentWalksStayDeterministic()
    {
        var forward = TestSpan.Create("Helper()");
        var find = TestSpan.Create("int");
        var original = await Fixes.Sentinels()
            .WithSource($$"""
                class C
                {
                    private int Helper() => "abc".IndexOf('x');
                    private int Forward() => {{forward}};
                    public {{find}} Find() => Helper();
                }
                """)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, forward)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, find)
            .RunAsync();

        var compilation = (await original.Document.Project.GetCompilationAsync())!;
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new PrimitiveSentinelAnalyzer());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => compilation
                .WithAnalyzers(analyzers, original.Document.Project.AnalyzerOptions)
                .GetAnalyzerDiagnosticsAsync(cancellation.Token));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(
            _ => compilation
                .WithAnalyzers(analyzers, original.Document.Project.AnalyzerOptions)
                .GetAnalyzerDiagnosticsAsync()));
        Assert.All(results, diagnostics => Assert.Equal(
            [DiagnosticIds.UncheckedHelperSentinel, DiagnosticIds.PrimitiveSentinelReturn],
            diagnostics.OrderBy(item => item.Location.SourceSpan.Start).Select(item => item.Id)));
    }

    private static async Task ExpectForwardFixes(string source, params TestSpan[] spans)
    {
        var test = Fixes.Sentinels()
            .InProject(MetadataProject)
            .WithSource(source)
            .ExpectCompiles();

        test = spans.Aggregate(
            test,
            (current, span) => current
                .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, span)
                .ExpectFixes(PrimitiveSentinelAnalyzer.ForwardRule, span, PrimitiveSentinelCodeFixProvider.Key));

        await test.RunAsync();
    }

    private static RoslynTestProject CreateMetadataProject()
    {
        var reference = Projects.Preview.CompileReference("ExternalMetadata", """
            public interface I<T> { int Find(T value); }
            public interface Inherited : I<string> { }
            public abstract class Base { public abstract int Find(string value); }
            public static class External
            {
                public static void Fixed(System.Func<int> callback) { }
                public static void Generic<T>(System.Func<T> callback) { }
            }
            """);
        return Projects.Preview.WithReference(reference);
    }
}
