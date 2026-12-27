using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NamedArgumentPolicyTests
{
    [Theory]
    [InlineData("class C { [CodingRules.AllowPositionalArguments] static void M(int x,int y) {} static void F() => M(1,2); }", 0)]
    [InlineData("class C { [CodingRules.AllowPositionalArguments] static void M(int x,int y) {} static void M(string x,string y) {} static void F() => M(\"a\",\"b\"); }", 1)]
    [InlineData("class C { [CodingRules.AllowPositionalArguments] static void M<T>(T x,T y) {} static void F() => M(1,2); }", 0)]
    [InlineData("class C { static void F() { [CodingRules.AllowPositionalArguments] void M(int x,int y) {} M(1,2); } }", 0)]
    [InlineData("static class E { [CodingRules.AllowPositionalArguments] public static void M(this string s,int x,int y) {} } class C { static void F() => \"a\".M(1,2); }", 0)]
    [InlineData("partial class C { [CodingRules.AllowPositionalArguments] static partial void M(int x,int y); static partial void M(int x,int y) {} static void F() => M(1,2); }", 0)]
    [InlineData("partial class C { static partial void M(int x,int y); [CodingRules.AllowPositionalArguments] static partial void M(int x,int y) {} static void F() => M(1,2); }", 0)]
    [InlineData("interface I { void M(int x,int y); } class C : I { [CodingRules.AllowPositionalArguments] public void M(int x,int y) {} static void F(I c) => c.M(1,2); }", 1)]
    [InlineData("interface I { [CodingRules.AllowPositionalArguments] void M(int x,int y); } class C : I { public void M(int x,int y) {} static void F(C c) => c.M(1,2); }", 1)]
    [InlineData("interface I { [CodingRules.AllowPositionalArguments] void M(int x,int y); } class C { static void F(I c) => c.M(1,2); }", 0)]
    [InlineData("class B { [CodingRules.AllowPositionalArguments] public virtual void M(int x,int y) {} } class C : B { public override void M(int x,int y) {} static void F(C c) => c.M(1,2); }", 1)]
    [InlineData("class B { [CodingRules.AllowPositionalArguments] public void M(int x,int y) {} } class C : B { static void F(C c) => c.M(1,2); }", 0)]
    [InlineData("class C { [CodingRules.AllowPositionalArguments] public C(int x,int y) {} static C F() => new(1,2); }", 0)]
    [InlineData("[method: CodingRules.AllowPositionalArguments] class C(int x,int y) { static C F() => new(1,2); }", 0)]
    [InlineData("[method: CodingRules.AllowPositionalArguments] struct C(int x,int y) { static C F() => new(1,2); }", 0)]
    [InlineData("[method: CodingRules.AllowPositionalArguments] record C(int x,int y) { static C F() => new(1,2); }", 0)]
    [InlineData("class B { [CodingRules.AllowPositionalArguments] public B(int x,int y) {} } class C() : B(1,2);", 0)]
    [InlineData("class A : System.Attribute { [CodingRules.AllowPositionalArguments] public A(int x,int y) {} } [A(1,2)] class C {}", 0)]
    [InlineData("delegate void D(int x,int y); class C { [CodingRules.AllowPositionalArguments] static void M(int x,int y) {} static void F() { D d=M; d(1,2); } }", 1)]
    [InlineData("class C { [CodingRules.AllowPositionalArguments] static void F() { M(1,2); } static void M(int x,int y) {} }", 1)]
    [InlineData("namespace CodingRules { class AllowPositionalArgumentsAttribute : System.Attribute {} } class C { [CodingRules.AllowPositionalArguments] static void M(int x,int y) {} static void F() => M(1,2); }", 1)]
    public async Task ExactShippedAnnotation(string source, int expected)
    {
        if (expected == 0)
        {
            await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes).WithSource(source).RunAsync();
            return;
        }

        await Fixes.NamedArguments()
            .WithSource(source)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule)
            .ExpectFixes(NamedArgumentAnalyzer.Rule, span: null, NamedArgumentCodeFixProvider.Key)
            .RunAsync();
    }

    [Fact]
    public async Task AnnotationSurvivesProducerMetadataAndIsBclOnly()
    {
        var producer = Projects.WithAttributes.CompileReference(
            "Producer",
            """
            public class P
            {
                [CodingRules.AllowPositionalArguments]
                public static void M(int first, int second) { }
                public static void N(int first, int second) { }
            }
            """);
        var arguments = TestSpan.Create("(1, 2)");
        var outcome = await Fixes.NamedArguments()
            .InProject(Projects.WithAttributes.WithReference(producer))
            .WithSource($$"""
                class C
                {
                    static void F()
                    {
                        P.M(1, 2);
                        P.N{{arguments}};
                    }
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles()
            .RunAsync();

        var model = await outcome.Document.GetSemanticModelAsync();
        Assert.Equal(
            "CodingRules.Shared",
            model!.Compilation.GetTypeByMetadataName("P")!
                .GetMembers("M")
                .Single()
                .GetAttributes()
                .Single()
                .AttributeClass!
                .ContainingAssembly
                .Name);
        Assert.DoesNotContain(
            typeof(AllowPositionalArgumentsAttribute).Assembly.GetReferencedAssemblies(),
            reference => reference.Name!.Contains("CodeAnalysis"));
        Assert.Null(
            typeof(AllowPositionalArgumentsAttribute)
                .GetCustomAttributes(typeof(ConditionalAttribute), false)
                .SingleOrDefault());
    }

    [Theory]
    [InlineData("static int M(int x,int y) => x;", "M(1,2)")]
    [InlineData("public C(int x,int y) {}", "new C(1,2)")]
    [InlineData("static T M<T>(T x,T y) => x;", "M(1,2)")]
    [InlineData("delegate int D(int x,int y); static D d = (x,y) => x;", "d(1,2)")]
    public async Task ConfigUsesCanonicalApiIds(string declaration, string call)
    {
        var source = "class C { " + declaration + " static object F() => " + call + "; }";
        var arguments = TestSpan.Create("(1,2)");
        var original = await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithSource(source.Mark(arguments))
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();

        var model = await original.Document.GetSemanticModelAsync();
        var root = await original.Document.GetSyntaxRootAsync();
        var owner = root!.DescendantNodes().First(node => node is InvocationExpressionSyntax or ObjectCreationExpressionSyntax);
        var symbol = (IMethodSymbol)model!.GetSymbolInfo(owner).Symbol!;
        var id = DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition)!;
        var entry = symbol.ContainingAssembly.Name + "::" + id.Replace("%", "%25").Replace("#", "%23").Replace(";", "%3B").Replace("|", "%7C");
        static string AllowValue(string target) => "malformed | Bad::M:%ZZ | " + target + " | M:*";

        var configured = await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithOption(NamedArgumentAnalyzer.Rule, "allow_positional_arguments", AllowValue(entry))
            .WithSource(source)
            .RunAsync();
        Assert.True(configured.Document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider
            .GetOptions((await configured.Document.GetSyntaxTreeAsync())!)
            .TryGetValue("dotnet_code_quality.CR0500.allow_positional_arguments", out var effective));
        Assert.Contains(entry, effective);
        var configuredCompilation = await configured.Document.Project.GetCompilationAsync();
        Assert.Contains(
            DocumentationCommentId.GetSymbolsForDeclarationId(id, configuredCompilation!),
            candidate => DocumentationCommentId.CreateDeclarationId(candidate) == id);

        if (id.Contains('~'))
        {
            var truncated = symbol.ContainingAssembly.Name + "::" + id.Substring(0, id.IndexOf('~'));
            await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
                .WithOption(NamedArgumentAnalyzer.Rule, "allow_positional_arguments", AllowValue(truncated))
                .WithSource(source.Mark(arguments))
                .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
                .RunAsync();
        }
    }

    [Fact]
    public async Task FileValueReplacesGlobalAndCanceledResolutionDoesNotPoisonCache()
    {
        var arguments = TestSpan.Create("(1,2)");
        var original = await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithSource($$"""
                class C
                {
                    static int M(int x,int y) => x;
                    static int F() => M{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var compilation = (await original.Document.Project.GetCompilationAsync())!;
        var id = DocumentationCommentId.CreateDeclarationId(compilation.GetTypeByMetadataName("C")!.GetMembers("M").Single())!;
        var entry = compilation.Assembly.Name + "::" + id;
        var options = new Options(entry, null);
        Assert.Empty(await AnalyzeOptions(options));
        Assert.Single(await AnalyzeOptions(new Options(entry, "")));
        Assert.Single(await AnalyzeOptions(new Options(entry, "wrong")));
        Assert.Empty(await AnalyzeOptions(new Options("", entry)));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => compilation
            .WithAnalyzers([new NamedArgumentAnalyzer()], new AnalyzerOptions([], options))
            .GetAnalyzerDiagnosticsAsync(cancellation.Token));
        Assert.Empty(await AnalyzeOptions(options));

        Task<ImmutableArray<Diagnostic>> AnalyzeOptions(AnalyzerConfigOptionsProvider provider)
        {
            return compilation
                .WithAnalyzers([new NamedArgumentAnalyzer()], new AnalyzerOptions([], provider))
                .GetAnalyzerDiagnosticsAsync();
        }
    }

    [Fact]
    public async Task NativeReservedIdTransportAndExplicitImplementationIsolation()
    {
        var arguments = TestSpan.Create("(1,2)");
        const string source = """
            interface I { int M(int x,int y); }
            class C : I
            {
                int I.M(int x,int y) => x;
                static int F(I c) => c.M(1,2);
            }
            """;
        var original = await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithSource(source.Mark(arguments))
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var compilation = (await original.Document.Project.GetCompilationAsync())!;
        var implementation = compilation.GetTypeByMetadataName("C")!.GetMembers().OfType<IMethodSymbol>()
            .Single(method => method.MethodKind == MethodKind.ExplicitInterfaceImplementation);
        var id = DocumentationCommentId.CreateDeclarationId(implementation)!;
        Assert.Contains("I#M", id);

        var raw = await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithOption(NamedArgumentAnalyzer.Rule, "allow_positional_arguments", compilation.Assembly.Name + "::" + id)
            .WithSource(source.Mark(arguments))
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        raw.Document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider
            .GetOptions((await raw.Document.GetSyntaxTreeAsync())!)
            .TryGetValue("dotnet_code_quality.CR0500.allow_positional_arguments", out var truncated);
        Assert.Equal(compilation.Assembly.Name + "::M:C.I", truncated);

        var encoded = id.Replace("#", "%23");
        var configured = await Fixes.NamedArguments()
            .WithOption(NamedArgumentAnalyzer.Rule, "allow_positional_arguments", compilation.Assembly.Name + "::" + encoded)
            .WithSource(source.Mark(arguments))
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles()
            .RunAsync();
        configured.Document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider
            .GetOptions((await configured.Document.GetSyntaxTreeAsync())!)
            .TryGetValue("dotnet_code_quality.CR0500.allow_positional_arguments", out var preserved);
        Assert.Equal(compilation.Assembly.Name + "::" + encoded, preserved);
        var current = (await configured.Document.Project.GetCompilationAsync())!;
        Assert.Contains(
            DocumentationCommentId.GetSymbolsForDeclarationId(Uri.UnescapeDataString(encoded), current),
            symbol => symbol is IMethodSymbol { MethodKind: MethodKind.ExplicitInterfaceImplementation }
                && DocumentationCommentId.CreateDeclarationId(symbol) == id);
    }

    private sealed class Options(string global, string? file) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions globalOptions = new Values(global);
        private readonly AnalyzerConfigOptions fileOptions = new Values(file);

        public override AnalyzerConfigOptions GlobalOptions => globalOptions;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => fileOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => fileOptions;
    }

    private sealed class Values(string? value) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string result)
        {
            result = value ?? "";
            return value is not null && key == "dotnet_code_quality.CR0500.allow_positional_arguments";
        }
    }
}
