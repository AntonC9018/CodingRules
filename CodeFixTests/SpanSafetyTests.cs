using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SpanSafetyTests
{
    [Theory]
    [InlineData("static int field = \" a \".Trim().Length;")]
    [InlineData("static bool Property { get; } = \" a \".Trim() == \"a\";")]
    [InlineData("int Property => \" a \".Trim().Length;")]
    [InlineData("int Property { get { return \" a \".Trim().Length; } }")]
    [InlineData("int this[int index] => \" a \".Trim().Length;")]
    [InlineData("int F(string text) { int Local(string value) => value.Trim().Length; return Local(text); }")]
    [InlineData("System.Func<string,int> field = text => text.Trim().Length;")]
    [InlineData("System.Func<string,int> field = delegate(string text) { return text.Trim().Length; };")]
    [InlineData("int value; void F(string text) => value = text.Trim().Length;")]
    [InlineData("int value; C() => value = \" a \".Trim().Length;")]
    [InlineData("int value; async System.Threading.Tasks.Task F(string text) => value = text.Trim().Length;")]
    [InlineData("int value; System.Func<string,System.Threading.Tasks.Task> F() => async text => value = text.Trim().Length;")]
    [InlineData("int F(string text) { switch(text) { default: return text.Trim().Length; } }")]
    [InlineData("int F(string text) { while(text.Trim().Length > 0) return 1; return 0; }")]
    [InlineData("bool F(string text) { try { return false; } catch(System.Exception e) when(e.Message.Trim() == \"a\") { return true; } }")]
    public async Task EligibleHostInsertsNoncapturingHelperAndSavedSourceCompiles(string member)
    {
        await Fixes.Spans()
            .WithSource("class C { " + member + " }")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule)
            .Fix(SpanTextAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("int F(string text) => text.Trim().Length + 1;")]
    [InlineData("long F(string text) => (long)text.Trim().Length;")]
    [InlineData("string F(string text) => $\"{text.Trim().Length}\";")]
    [InlineData("int F(string? text) => text.Trim().Length;")]
    [InlineData("int F(string text) => text.Trim().Length; static void Next() { Observe(); } static void Observe([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) {}")]
    [InlineData("int this[int i, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0] => line; int F(string text) => text.Trim().Length; int Next() => this[0];")]
    [InlineData("static bool Observe(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string expression = \"\") => value; bool F(string text) => Observe(text.Trim() == \"a\");")]
    public async Task ObserverOrOlderPolicyConflictOmitsOnlyThatRoot(string member)
    {
        var safe = TestSpan.Create("text.Trim()");
        var source = "class C { " + member + $" int Safe(string text) => {safe}.Length; }}";

        // Later CallerLineNumber calls can also observe a preceding safe member.
        var test = Fixes.Spans()
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, safe)
            .ExpectFixes(SpanTextAnalyzer.Rule, safe, SpanTextCodeFixProvider.Key);

        if (member.Contains("string?"))
        {
            await test.RunAsync();
            return;
        }

        await test
            .Fix(SpanTextAnalyzer.Rule).On(safe)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task AllOlderUnrelatedRootsSurviveAndGeneratedHelperAddsNone()
    {
        var other = TestSpan.Create("(1 + x * 2, 1)");
        var decision = TestSpan.Create("text.Length == 1 ? text : null");
        var inspect = TestSpan.Create("text.Trim()");
        var source = $$"""
            class C
            {
                static int Use(int x, int y) => x;
                static int Other(int x) => Use{{other}};
                static bool Conditions(string first, string second) => first.Length == 0 && second.Length == 0;
                static string? Decision(string text) { if (text == "") return null; return {{decision}}; }
                static int Inspect(string text) => {{inspect}}.Length;
            }
            """;

        await Fixes.Spans()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfSpans())
            .WithSource(source)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, other)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, decision)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, inspect)
            .Fix(SpanTextAnalyzer.Rule).On(inspect)
            .ExpectCompiles()
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, other)
            .ExpectDiagnostic(ExplicitReturnDecisionAnalyzer.Rule, decision)
            .RunAsync();
    }

    [Fact]
    public async Task TriviaFreshNamesVisibleDiscardAndExplicitCallerConstantsAreRetained()
    {
        var trim = TestSpan.Create("\" a \".Trim()");
        var source = $$"""
            class C { static void Observe([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) {} int F() { int _ = 4; int InspectTextLength = _; string sourceText = "x";
            // before
            var result = {{trim}}.Length; // after
            Observe(line: 42); return result + InspectTextLength + sourceText.Length; } }
            """;

        var outcome = await Fixes.Spans()
            .WithOption("indent_style", "space")
            .WithOption("indent_size", "2")
            .WithOption("end_of_line", "lf")
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var locals = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Select(variable => variable.Identifier.ValueText)
            .ToArray();
        Assert.Contains("InspectTextLength", locals);
        Assert.Contains("sourceText", locals);
        var helper = Assert.Single(root.DescendantNodes().OfType<LocalFunctionStatementSyntax>());
        Assert.NotEqual("InspectTextLength", helper.Identifier.ValueText);
        Assert.NotEmpty(helper.ParameterList.Parameters);
        Assert.All(helper.ParameterList.Parameters, parameter => Assert.NotEqual("sourceText", parameter.Identifier.ValueText));
        Assert.Contains("// before", outcome.Text);
        Assert.Contains("// after", outcome.Text);
        Assert.Contains("Observe(line: 42)", outcome.Text);
        Assert.DoesNotContain("_ = source", outcome.Text);
        Assert.DoesNotContain("\r\n", outcome.Text);
    }

    [Theory]
    [InlineData("#pragma warning disable CR0700\nint Suppressed(string text) => text.Trim().Length;\n#pragma warning restore CR0700\n")]
    [InlineData("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Readability\", \"CR0700\", Justification=\"Fixture\")] int Suppressed(string text) => text.Trim().Length;\n")]
    public async Task OrdinaryScopedSuppressionsDoNotDisableNeighbors(string suppressed)
    {
        var active = TestSpan.Create("text.Trim()");

        await Analyzers.For<SpanTextAnalyzer>(Projects.CSharp12)
            .WithSource("class C {\n" + suppressed + $"int Active(string text) => {active}.Length; }}")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, active)
            .RunAsync();
    }

    [Fact]
    public async Task SeverityAndGeneratedCodeUseNormalAnalyzerDriverConfiguration()
    {
        await Analyzers.For<SpanTextAnalyzer>(Projects.CSharp12)
            .WithSeverity(ReportDiagnostic.Suppress)
            .WithSource("class C { int F(string text) => text.Trim().Length; }")
            .RunAsync();

        await Analyzers.For<SpanTextAnalyzer>(Projects.CSharp12)
            .WithSource("// <auto-generated/>\nclass C { int F(string text) => text.Trim().Length; }")
            .RunAsync();

        var trim = TestSpan.Create("text.Trim()");
        await Analyzers.For<SpanTextAnalyzer>(Projects.CSharp12)
            .WithSeverity(ReportDiagnostic.Info)
            .WithSource($"class C {{ int F(string text) => {trim}.Length; }}")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim, DiagnosticSeverity.Info)
            .RunAsync();
    }

    [Fact]
    public async Task CachedActionDoesNotApplyToDifferentWorkspaceSnapshot()
    {
        var trim = TestSpan.Create("text.Trim()");
        var original = await Fixes.Spans()
            .WithSource($"class C {{ int F(string text) => {trim}.Length; }}")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .RunAsync();

        var document = await OpenAsync(original.Document);
        var action = Assert.Single(await RegisterActionsAsync(
            document,
            Assert.Single(original.Diagnostics)));
        var current = document.WithText(SourceText.From("class C { int F(string text) => text.Length; }"));
        Assert.True(document.Project.Solution.Workspace.TryApplyChanges(current.Project.Solution));

        var operation = Assert.Single(
            (await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>());
        Assert.Equal(
            (await current.GetTextAsync()).ToString(),
            (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString());
    }

    [Fact]
    public async Task ConcurrentCancellationDoesNotPoisonLaterCompilationAnalysis()
    {
        var trim = TestSpan.Create("text.Trim()");
        var original = await Fixes.Spans()
            .WithSource($"class C {{ int F(string text) => {trim}.Length; }}")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .RunAsync();

        var compilation = (await original.Document.Project.GetCompilationAsync())!;
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new SpanTextAnalyzer());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => compilation
                .WithAnalyzers(analyzers, original.Document.Project.AnalyzerOptions)
                .GetAnalyzerDiagnosticsAsync(cancellation.Token));

        var runs = await Task.WhenAll(Enumerable.Range(0, 4).Select(
            _ => compilation
                .WithAnalyzers(analyzers, original.Document.Project.AnalyzerOptions)
                .GetAnalyzerDiagnosticsAsync()));
        Assert.All(runs, diagnostics => Assert.Single(diagnostics));
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task FixAllReplansSavedNestedAndMultipleDocumentsAndIsIdempotent(FixAllScope scope)
    {
        var main = new SpanGroup("C");
        var secondTrim = TestSpan.Create("text.TrimEnd()");
        var secondSource = $"partial class C {{ int Other(string text) => {secondTrim}.Length; }}";
        var other = new SpanGroup("D");
        TestSpan[] remaining = scope switch
        {
            FixAllScope.Document => [secondTrim, .. other.Spans],
            FixAllScope.Project => [.. other.Spans],
            _ => [],
        };

        var fixedAll = Fixes.Spans()
            .WithSource(main.Source)
            .WithAdditionalSource("Second.cs", secondSource)
            .WithAdditionalProject("Other.cs", other.Source)
            .Fix(SpanTextAnalyzer.Rule, SpanTextCodeFixProvider.Key).OnAll(scope)
            .ExpectCompiles();

        fixedAll = remaining.Length == 0
            ? fixedAll.ExpectNoDiagnostics()
            : remaining.Aggregate(fixedAll, (chain, span) => chain.ExpectDiagnostic(SpanTextAnalyzer.Rule, span));

        await fixedAll.RunAsync();
    }

    [Fact]
    public async Task InitializerFixAllReservesFreshMembersAcrossPartialsAndKeepsImportedCalls()
    {
        var first = TestSpan.Create("\" a \".Trim()");
        var second = TestSpan.Create("\" b \".Trim()");
        var mainSource = $$"""
            using static Utility;
            public partial class C
            {
                static int P = {{first}}.Length;
                public static string Run() => InspectTextLength(" z ").ToString();
            }
            """;
        var otherSource = $$"""
            public static class Utility
            {
                public static int InspectTextLength(string text) => 7;
            }
            public partial class C
            {
                static int Q = {{second}}.Length;
            }
            """;

        var outcome = await Fixes.Spans()
            .WithSource(mainSource)
            .WithAdditionalSource("Other.cs", otherSource)
            .ExpectOutput("7")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, first)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, second)
            .Fix(SpanTextAnalyzer.Rule, SpanTextCodeFixProvider.Key).OnAll(FixAllScope.Project)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        var mainMethods = (await outcome.Document.GetSyntaxRootAsync())!
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Select(method => method.Identifier.ValueText).ToArray();
        var otherMethods = CSharpSyntaxTree.ParseText(await outcome.GetTextAsync("Other.cs"))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(method => method.Identifier.ValueText).ToArray();
        var generated = mainMethods.Concat(otherMethods)
            .Where(name => name is not ("InspectTextLength" or "Run"))
            .ToArray();
        Assert.Equal(2, generated.Length);
        Assert.Equal(2, generated.Distinct().Count());
    }

    [Fact]
    public async Task CachedInitializerActionReplansWhenAnotherPartialAddsNameReference()
    {
        var trim = TestSpan.Create("\" a \".Trim()");
        var original = await Fixes.Spans()
            .WithSource($"public partial class C {{ static int P = {trim}.Length; }}")
            .WithAdditionalSource("Other.cs", "public partial class C { public static string Run() => \"7\"; }")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .RunAsync();

        var document = await OpenAsync(original.Document);
        var action = Assert.Single(await RegisterActionsAsync(
            document,
            Assert.Single(original.Diagnostics)));
        var other = document.Project.Documents.Single(item => item.Id != document.Id);
        const string otherSource = "using static Utility; public static class Utility { public static int InspectTextLength(string text) => 7; } public partial class C { public static string Run() => InspectTextLength(\" z \").ToString(); }";
        var current = other.WithText(SourceText.From(otherSource));
        Assert.True(document.Project.Solution.Workspace.TryApplyChanges(current.Project.Solution));

        var operation = Assert.Single(
            (await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>());
        var changed = (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
        var changedMethods = CSharpSyntaxTree.ParseText(changed)
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(method => method.Identifier.ValueText).ToArray();
        Assert.Single(changedMethods);
        Assert.NotEqual("InspectTextLength", changedMethods[0]);
        await Fixes.Spans()
            .WithSource(changed)
            .WithAdditionalSource("Other.cs", otherSource)
            .ExpectOutput("7")
            .RunAsync();
    }

    /// <summary>Copies the document's project into a workspace that accepts changes.</summary>
    private static async Task<Document> OpenAsync(Document document)
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject(ProjectInfo.Create(
            document.Project.Id,
            VersionStamp.Default,
            document.Project.Name,
            document.Project.AssemblyName,
            LanguageNames.CSharp,
            compilationOptions: document.Project.CompilationOptions,
            parseOptions: document.Project.ParseOptions,
            metadataReferences: document.Project.MetadataReferences));
        foreach (var source in document.Project.Documents)
        {
            workspace.AddDocument(project.Id, source.Name, await source.GetTextAsync());
        }

        return workspace.CurrentSolution.Projects.Single().Documents.Single(source => source.Name == document.Name);
    }

    private static async Task<List<CodeAction>> RegisterActionsAsync(Document document, Diagnostic diagnostic)
    {
        var actions = new List<CodeAction>();
        await new SpanTextCodeFixProvider().RegisterCodeFixesAsync(
            new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None));
        return actions;
    }

    private sealed class SpanGroup
    {
        private readonly TestSpan localTrim = TestSpan.Create("value.Trim()");
        private readonly TestSpan eqTrim = TestSpan.Create("text.Trim()");

        public SpanGroup(string typeName)
        {
            Source = $$"""
                partial class {{typeName}}
                {
                    int A(string text)
                    {
                        int Local(string value) => {{localTrim}}.Length;
                        return text.Trim().Length + Local(text);
                    }

                    bool B(string text) => {{eqTrim}} == "a";
                }
                """;
            Spans = [localTrim, eqTrim];
        }

        public string Source { get; }

        public TestSpan[] Spans { get; }
    }
}
