using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NamedArgumentInteractionTests
{
    [Fact]
    public async Task CachedActionDoesNotRedirectToNewCallAtOldSpan()
    {
        var arguments = TestSpan.Create("(1,2)");
        var original = await Fixes.NamedArguments()
            .WithSource($$"""
                class C
                {
                    static int M(int x,int y) => x;
                    static int F() => M{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var document = await AttachToWorkspaceAsync(original.Document);
        var workspace = document.Project.Solution.Workspace;
        var action = await RegisterSingleActionAsync(document, Assert.Single(original.Diagnostics));
        var inserted = original.Text.Replace("static int F() => M(1,2);", "static int G() => M(3,4); static int F() => M(1,2);");
        Assert.True(workspace.TryApplyChanges(document.WithText(SourceText.From(inserted)).Project.Solution));
        var operation = Assert.Single((await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>());
        Assert.Equal(inserted, (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString());
    }

    [Fact]
    public async Task CachedActionRechecksCurrentPolicyWithUnchangedSource()
    {
        var arguments = TestSpan.Create("(1,2)");
        var original = await Fixes.NamedArguments()
            .WithSource(
                "/Test.cs",
                $$"""
                class C
                {
                    static int M(int x,int y) => x;
                    static int F() => M{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var document = await AttachToWorkspaceAsync(original.Document);
        var workspace = document.Project.Solution.Workspace;
        var action = await RegisterSingleActionAsync(document, Assert.Single(original.Diagnostics));
        var compilation = (await document.Project.GetCompilationAsync())!;
        var id = DocumentationCommentId.CreateDeclarationId(compilation.GetTypeByMetadataName("C")!.GetMembers("M").Single());
        var updated = document.Project
            .AddAnalyzerConfigDocument(
                ".editorconfig",
                SourceText.From("root=true\n[*.cs]\ndotnet_code_quality.CR0500.allow_positional_arguments = "
                    + compilation.Assembly.Name + "::" + id),
                filePath: "/.editorconfig")
            .Project.GetDocument(document.Id)!;
        Assert.True(workspace.TryApplyChanges(updated.Project.Solution));
        var operation = Assert.Single((await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>());
        var changed = operation.ChangedSolution.GetDocument(document.Id)!;
        Assert.Equal((await updated.GetTextAsync()).ToString(), (await changed.GetTextAsync()).ToString());
        var changedCompilation = (await changed.Project.GetCompilationAsync())!;
        var remaining = await changedCompilation
            .WithAnalyzers([new NamedArgumentAnalyzer()], changed.Project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync();
        Assert.Empty(remaining);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FixAllPropagatesCancellationDuringDiagnosticRetrieval(bool cancelExecution)
    {
        var source = "class C { static int M(int x,int y) => x; static void F() {"
            + string.Concat(Enumerable.Range(0, 30).Select(index => "M(" + index + "," + (index + 1) + ");")) + "} }";
        var original = await Fixes.NamedArguments()
            .WithSource(source)
            .ExpectDiagnosticCount(NamedArgumentAnalyzer.Rule, 30)
            .RunAsync();
        using var execution = new CancellationTokenSource();
        using var contextCancellation = new CancellationTokenSource();
        var diagnosticProvider = new CancelDuringRetrieval(original.Diagnostics, cancelExecution ? execution : contextCancellation);
        var provider = new NamedArgumentCodeFixProvider();
        var context = new FixAllContext(
            original.Document,
            provider,
            FixAllScope.Document,
            NamedArgumentCodeFixProvider.Key,
            provider.FixableDiagnosticIds,
            diagnosticProvider,
            contextCancellation.Token);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => action!.GetOperationsAsync(execution.Token));
        Assert.True(diagnosticProvider.ReceivedCanceledToken);
    }

    [Theory]
    [InlineData("#pragma warning disable CR0500\n", "#pragma warning restore CR0500\n")]
    [InlineData("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Readability\",\"CR0500\")]\n", "")]
    public async Task SuppressionRestoresNeighborAndKeepsOtherFamily(string before, string after)
    {
        var keptCall = TestSpan.Create("xs.ToDictionary(x=>x,x=>x)");
        var neighborArgs = TestSpan.Create("(x=>x,x=>x)");
        var neighborCall = TestSpan.Create($"xs.ToDictionary{neighborArgs}");
        var outcome = await Analyzers.For<NamedArgumentAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(new PipelineAnalyzer())
            .WithSource($$"""
                using System.Linq;
                class C
                {
                {{before}}static object Kept(int[] xs) => {{keptCall}};
                {{after}}static object Neighbor(int[] xs) => {{neighborCall}};
                }
                """)
            .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, keptCall)
            .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, neighborCall)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, neighborArgs)
            .RunAsync();

        var compilation = await outcome.Document.Project.GetCompilationAsync();
        var all = await compilation!.WithAnalyzers(
            [new NamedArgumentAnalyzer()],
            new CompilationWithAnalyzersOptions(
                outcome.Document.Project.AnalyzerOptions,
                onAnalyzerException: null,
                concurrentAnalysis: true,
                logAnalyzerExecutionTime: false,
                reportSuppressedDiagnostics: true))
            .GetAnalyzerDiagnosticsAsync();
        // The SuppressMessage attribute is itself an accepted string/string call
        // and inherits the containing member's suppression.
        Assert.Equal(before.StartsWith("#", StringComparison.Ordinal) ? 2 : 3, all.Length);
        Assert.Equal(all.Length - 1, all.Count(diagnostic => diagnostic.IsSuppressed));
    }

    [Fact]
    public async Task SelectorOverlapSupportsEitherFixOrder()
    {
        var arguments = TestSpan.Create("(x=>x,x=>x)");
        var call = TestSpan.Create($"xs.ToDictionary{arguments}");
        var test = Fixes.NamedArguments()
            .WithAdditionalAnalyzers(new PipelineAnalyzer())
            .WithAdditionalCodeFixes(new PipelineCodeFixProvider())
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static object F(int[] xs) => {{call}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule, call);

        await test
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        await test
            .Fix(PipelineAnalyzer.SelectorsRule, PipelineCodeFixProvider.SelectorsKey).On(call)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task StaleDiagnosticReadsUpdatedPolicy()
    {
        var arguments = TestSpan.Create("(1,2)");
        var original = await Fixes.NamedArguments()
            .WithSource(
                "/Test.cs",
                $$"""
                class C
                {
                    static int M(int x,int y) => x;
                    static int F() => M{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var document = original.Document;
        var diagnostic = Assert.Single(original.Diagnostics);
        var compilation = await document.Project.GetCompilationAsync();
        var id = DocumentationCommentId.CreateDeclarationId(compilation!.GetTypeByMetadataName("C")!.GetMembers("M").Single());
        var updated = document.Project
            .AddAnalyzerConfigDocument(
                ".editorconfig",
                SourceText.From("root=true\n[*.cs]\ndotnet_code_quality.CR0500.allow_positional_arguments = "
                    + compilation.Assembly.Name + "::" + id),
                filePath: "/.editorconfig")
            .Project.GetDocument(document.Id)!;
        var updatedDiagnostics = await (await updated.Project.GetCompilationAsync())!
            .WithAnalyzers([new NamedArgumentAnalyzer()], updated.Project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync();
        Assert.Empty(updatedDiagnostics);
        Assert.Empty(await RegisterActionsAsync(updated, diagnostic));

        var cleared = updated.Project
            .RemoveAnalyzerConfigDocument(updated.Project.AnalyzerConfigDocuments.Single().Id)
            .GetDocument(document.Id)!;
        var clearedDiagnostics = await (await cleared.Project.GetCompilationAsync())!
            .WithAnalyzers([new NamedArgumentAnalyzer()], cleared.Project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync();
        Assert.Single(clearedDiagnostics);
        Assert.Single(await RegisterActionsAsync(cleared, diagnostic));
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task FixAllRediscoversNestedSitesPerScopeAndIsIdempotent(FixAllScope scope)
    {
        var main = new NestedCalls("C");
        var sameProject = new NestedCalls("D");
        var otherProject = new NestedCalls("E");
        NestedCalls[] outOfScope = scope switch
        {
            FixAllScope.Document => [sameProject, otherProject],
            FixAllScope.Project => [otherProject],
            _ => [],
        };

        var fixedAll = Fixes.NamedArguments()
            .WithSource(main.Source)
            .WithAdditionalSource("Second.cs", sameProject.Source)
            .WithAdditionalProject("Other.cs", otherProject.Source)
            .Fix(NamedArgumentAnalyzer.Rule).OnAll(scope)
            .ExpectCompiles();
        if (outOfScope.Length == 0)
        {
            await fixedAll.ExpectNoDiagnostics().RunAsync();
            return;
        }

        await outOfScope
            .SelectMany(file => file.Spans)
            .Aggregate(fixedAll, (chain, span) => chain.ExpectDiagnostic(NamedArgumentAnalyzer.Rule, span))
            .RunAsync();
    }

    [Fact]
    public async Task FixAllHonorsCancellation()
    {
        var arguments = TestSpan.Create("(1,2)");
        var original = await Fixes.NamedArguments()
            .WithSource($$"""
                class C
                {
                    static int M(int x,int y) => x;
                    static int F() => M{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var provider = new NamedArgumentCodeFixProvider();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new FixAllContext(
            original.Document,
            provider,
            FixAllScope.Document,
            NamedArgumentCodeFixProvider.Key,
            provider.FixableDiagnosticIds,
            new KnownDiagnostics(original.Diagnostics),
            cancellation.Token);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => action!.GetOperationsAsync(cancellation.Token));
    }

    private static async Task<Document> AttachToWorkspaceAsync(Document document)
    {
        var workspace = document.Project.Solution.Workspace;
        var text = await document.GetTextAsync();
        var projectInfo = ProjectInfo.Create(
            document.Project.Id,
            VersionStamp.Default,
            document.Project.Name,
            document.Project.AssemblyName,
            document.Project.Language,
            compilationOptions: document.Project.CompilationOptions,
            parseOptions: document.Project.ParseOptions,
            metadataReferences: document.Project.MetadataReferences,
            documents:
            [
                DocumentInfo.Create(
                    document.Id,
                    document.Name,
                    loader: TextLoader.From(TextAndVersion.Create(text, VersionStamp.Default)),
                    filePath: document.FilePath),
            ]);
        Assert.True(workspace.TryApplyChanges(workspace.CurrentSolution.AddProject(projectInfo)));
        return workspace.CurrentSolution.GetDocument(document.Id)!;
    }

    private static async Task<CodeAction> RegisterSingleActionAsync(Document document, Diagnostic diagnostic)
    {
        return Assert.Single(await RegisterActionsAsync(document, diagnostic));
    }

    private static async Task<List<CodeAction>> RegisterActionsAsync(Document document, Diagnostic diagnostic)
    {
        var actions = new List<CodeAction>();
        await new NamedArgumentCodeFixProvider().RegisterCodeFixesAsync(
            new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None));
        return actions;
    }

    private sealed class CancelDuringRetrieval(ImmutableArray<Diagnostic> diagnostics, CancellationTokenSource cancellation)
        : FixAllContext.DiagnosticProvider
    {
        public bool ReceivedCanceledToken { get; private set; }

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken token)
        {
            Assert.False(token.IsCancellationRequested);
            cancellation.Cancel();
            ReceivedCanceledToken = token.IsCancellationRequested;
            return Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken token)
        {
            return Task.FromResult(Enumerable.Empty<Diagnostic>());
        }

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken token)
        {
            return GetDocumentDiagnosticsAsync(project.Documents.First(), token);
        }
    }

    private sealed class NestedCalls
    {
        private readonly TestSpan first = TestSpan.Create("(1,2)");
        private readonly TestSpan second = TestSpan.Create("(3,4)");
        private readonly TestSpan outer;

        public NestedCalls(string typeName)
        {
            outer = TestSpan.Create($"(M{first},M{second})");
            Source = $$"""
                class {{typeName}}
                {
                    static int M(int x,int y) => x;
                    static int F() => M{{outer}};
                }
                """;
        }

        public string Source { get; }

        public IEnumerable<TestSpan> Spans => [outer, first, second];
    }
}
