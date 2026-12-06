using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SpanClassificationTests
{
    [Theory]
    [InlineData("text.Trim().Length", "int")]
    [InlineData("(text.TrimStart()).Length", "int")]
    [InlineData("((text.TrimEnd())).Length", "int")]
    [InlineData("text.Trim() == \"a\"", "bool")]
    [InlineData("\"a\" == text.TrimStart()", "bool")]
    [InlineData("text.TrimEnd() != \"\"", "bool")]
    [InlineData("\"a\" != (text.Trim())", "bool")]
    [InlineData("text.Trim() == nameof(C)", "bool")]
    [InlineData("text.TrimStart() == Expected", "bool")]
    [InlineData("\"\\\"\\n\\0\" == text.TrimEnd()", "bool")]
    public async Task ExactImmediateCatalogueHasSavedCompliantAction(string expression, string type)
    {
        var outcome = await Fixes.Spans()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfSpans())
            .WithSource("class C { const string Expected = \"a\"; static " + type + " F(string text) => " + expression + "; }")
            .Fix(SpanTextAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("global::System.MemoryExtensions.AsSpan(text:", outcome.Text);
        Assert.DoesNotContain(".ToString(", outcome.Text);
        Assert.DoesNotContain("text.Trim", outcome.Text);
    }

    [Theory]
    [InlineData("text.Trim('x').Length")]
    [InlineData("text.Trim(new char[0]).Length")]
    [InlineData("text.Trim().Trim().Length")]
    [InlineData("text.Substring(1).Length")]
    [InlineData("text[1..].Length")]
    [InlineData("text.Trim().StartsWith(\"a\") ? 1 : 0")]
    [InlineData("text.Trim() == null ? 1 : 0")]
    [InlineData("text.Trim() == other ? 1 : 0")]
    [InlineData("(object)text.Trim() == (object)\"a\" ? 1 : 0")]
    [InlineData("text?.Trim().Length ?? 0")]
    public async Task OutsideFiniteCatalogueIsManual(string expression)
    {
        await Analyzers.For<SpanTextAnalyzer>(Projects.CSharp12)
            .WithSource("class C { static int F(string text, string other) => " + expression + "; }")
            .RunAsync();
    }

    [Theory]
    [InlineData("class Text { public Text Trim() => this; public int Length => 0; } class C { int F(Text text) => text.Trim().Length; }")]
    [InlineData("class C { int F(dynamic text) => text.Trim().Length; }")]
    [InlineData("class C { string F(string text) => text.Trim(); string field = \" a \".Trim(); }")]
    [InlineData("class C { string F(string text) { var owned = text.Trim(); return owned.Length == 0 ? null! : owned; } }")]
    [InlineData("class C { static System.Linq.Expressions.Expression<System.Func<string,int>> E = text => text.Trim().Length; }")]
    [InlineData("class C { int F(string text) => text.Trim(/* keep */).Length; }")]
    [InlineData("class C { unsafe int F(string text) => text.Trim().Length; }")]
    [InlineData("class C { int F(string text) { label: return text.Trim().Length; } }")]
    [InlineData("class C { static int Use(int value) => value; int F(string text) => Use(text.Trim().Length); }")]
    [InlineData("class C { static string Get(int value) => \" a \"; int F() => Get(1).Trim().Length; }")]
    [InlineData("namespace System { public static class MemoryExtensions {} } class C { int F(string text) => text.Trim().Length; }")]
    [InlineData("namespace System { public ref struct ReadOnlySpan<T> {} } class C { int F(string text) => text.Trim().Length; }")]
    [InlineData("class C { System.Collections.Generic.Dictionary<string,string> F(string text) => new System.Collections.Generic.Dictionary<string,string> { [text.Trim()] = text.Trim() }; }")]
    [InlineData("class C { System.Collections.Generic.IEnumerable<string> F(string text) { yield return text.Trim(); } }")]
    [InlineData("class C { System.Collections.Generic.IEnumerable<string> F(string[] texts) => System.Linq.Enumerable.Select(texts, text => text.Trim()); }")]
    [InlineData("class C { int F(string text) => System.MemoryExtensions.Trim(System.MemoryExtensions.AsSpan(text)).Length; }")]
    [InlineData("class C { string F(string text) => System.MemoryExtensions.Trim(System.MemoryExtensions.AsSpan(text)).ToString(); }")]
    [InlineData("class C {\n#nullable enable\nstatic int field = \" a \".Trim().Length;\n#nullable disable\n}")]
    public async Task UnsafeAndLookalikeRootsNeverPromiseAnAction(string source)
    {
        var project = Projects.CSharp12.WithCompilationOptions(options => options.WithAllowUnsafe(true));

        await Analyzers.For<SpanTextAnalyzer>(project)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("2.0", 0)]
    [InlineData("2.1", 3)]
    public async Task ActualNetstandardSurfaceControlsAvailability(string version, int expected)
    {
        var folder = NuGetTestPaths.GetNetstandardReferenceDirectory(version);
        var project = NetstandardProject(Directory.GetFiles(folder, "*.dll"));
        const string source = "class C { int A(string text) => text.Trim().Length; bool B(string text) => text.TrimStart() == \"a\"; int D(string text) => text.TrimEnd().Length; }";

        var test = Fixes.Spans()
            .InProject(project)
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnosticCount(SpanTextAnalyzer.Rule, expected);
        if (expected == 0)
        {
            await test.RunAsync();
            return;
        }

        await test
            .Fix(SpanTextAnalyzer.Rule).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task RealSystemMemoryBackedNetstandard20SupportsOnlyAvailableSignatures()
    {
        var packages = NuGetTestPaths.GetPackagesDirectory();
        var folder = NuGetTestPaths.GetNetstandardReferenceDirectory("2.0");
        var memory = Path.Combine(packages, "system.memory/4.5.5/lib/netstandard2.0/System.Memory.dll");
        Assert.True(File.Exists(memory), memory);
        var project = NetstandardProject(Directory.GetFiles(folder, "*.dll").Append(memory));
        var trimLength = TestSpan.Create("text.Trim()");
        var trimEquals = TestSpan.Create("text.Trim()");
        var source = $$"""
            class C
            {
                int A(string text) => {{trimLength}}.Length;
                bool B(string text) => {{trimEquals}} == "a";
                int D(string text) => text.TrimStart().Length;
                int E(string text) => text.TrimEnd().Length;
            }
            """;

        var test = Fixes.Spans()
            .InProject(project)
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trimLength)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trimEquals);

        var original = await test.RunAsync();
        var model = (await original.Document.GetSemanticModelAsync())!;
        var root = (await original.Document.GetSyntaxRootAsync())!;
        foreach (var invocation in root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(node => node.Expression.ToString().EndsWith("TrimStart") || node.Expression.ToString().EndsWith("TrimEnd")))
        {
            Assert.Single(((IInvocationOperation)model.GetOperation(invocation)!).TargetMethod.Parameters);
        }

        await test
            .Fix(SpanTextAnalyzer.Rule).On(trimLength, trimEquals)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp7)]
    [InlineData(LanguageVersion.CSharp8)]
    [InlineData(LanguageVersion.CSharp12)]
    public async Task LanguageOptionsDoNotMoveSpansIntoAsyncOrIteratorState(LanguageVersion language)
    {
        var project = Projects.CSharp12.WithLanguageVersion(language);
        var prefix = "#nullable disable\n";
        if (language < LanguageVersion.CSharp8)
        {
            project = project.WithNullable(NullableContextOptions.Disable);
            prefix = "";
        }

        var asyncTrim = TestSpan.Create("text.Trim()");
        var iteratorTrim = TestSpan.Create("text.Trim()");
        var source = $$"""
            {{prefix}}class C
            {
                static async System.Threading.Tasks.Task<int> F(string text)
                {
                    await System.Threading.Tasks.Task.Yield();
                    return {{asyncTrim}}.Length;
                }

                static System.Collections.Generic.IEnumerable<int> G(string text)
                {
                    yield return {{iteratorTrim}}.Length;
                }
            }
            """;

        await Fixes.Spans()
            .InProject(project)
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfSpans())
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, asyncTrim)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, iteratorTrim)
            .Fix(SpanTextAnalyzer.Rule).On(asyncTrim, iteratorTrim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    private static RoslynTestProject NetstandardProject(IEnumerable<string> paths)
    {
        return RoslynTestProject
            .Referencing([.. paths.Select(path => MetadataReference.CreateFromFile(path))])
            .WithLanguageVersion(LanguageVersion.CSharp12)
            .WithNullable(NullableContextOptions.Enable);
    }
}
