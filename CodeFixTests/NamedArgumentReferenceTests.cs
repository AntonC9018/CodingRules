using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NamedArgumentReferenceTests
{
    private static readonly RoslynTestProject BaseProject = Projects.Preview
        .WithReference(typeof(AllowPositionalArgumentsAttribute).Assembly);

    [Theory]
    [InlineData("2.0")]
    [InlineData("2.1")]
    public async Task RealNetstandardReferenceDefinitions(string version)
    {
        var folder = NuGetTestPaths.GetNetstandardReferenceDirectory(version);
        Assert.True(Directory.Exists(folder), folder);
        var references = Directory.GetFiles(folder, "*.dll")
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();
        var project = RoslynTestProject.Referencing(references)
            .WithLanguageVersion(Microsoft.CodeAnalysis.CSharp.LanguageVersion.Preview)
            .WithNullable(NullableContextOptions.Enable);

        var arguments = TestSpan.Create("(\"a\",\"b\")");
        // GetRelativePath is unavailable on netstandard2.0. Use String.Compare as
        // the eligible genuine framework control on that reference surface.
        var body = version == "2.0"
            ? $"static int F() {{ System.Math.Max(1,2); string.Equals(\"a\",\"b\"); \"a\".Replace('a','b'); System.IO.Path.Combine(\"a\",\"b\"); return string.Compare{arguments}; }}"
            : $"static string F() {{ System.Math.Max(1,2); string.Equals(\"a\",\"b\"); \"a\".Replace('a','b'); System.IO.Path.Combine(\"a\",\"b\"); return System.IO.Path.GetRelativePath{arguments}; }}";

        var outcome = await Fixes.NamedArguments()
            .InProject(project)
            .WithSource($$"""
                class C
                {
                    {{body}}
                }
                """)
            .ExpectCompiles()
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles()
            .RunAsync();

        var model = await outcome.Document.GetSemanticModelAsync();
        var framework = model!.Compilation.GetSpecialType(SpecialType.System_String).ContainingAssembly.Identity;
        Assert.Equal("netstandard", framework.Name);
        Assert.Equal("cc7b13ffcd2ddd51", string.Concat(framework.PublicKeyToken.Select(value => value.ToString("x2"))));
    }

    [Fact]
    public async Task MetadataConstructorRegistrationRoundtripsInNativeConfig()
    {
        var producer = BaseProject.CompileReference("ExternalProducer", "public class P { public P(int x,int y) {} }");
        var consumerProject = BaseProject.WithReference(producer);
        var arguments = TestSpan.Create("(1,2)");
        var outcome = await Analyzers.For<NamedArgumentAnalyzer>(consumerProject)
            .WithSource($$"""
                class C
                {
                    static object F() => new P{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();

        var imported = (await outcome.Document.Project.GetCompilationAsync())!
            .GetTypeByMetadataName("P")!
            .InstanceConstructors
            .Single();
        var id = DocumentationCommentId.CreateDeclarationId(imported)!;
        Assert.Equal("M:P.#ctor(System.Int32,System.Int32)", id);

        await Analyzers.For<NamedArgumentAnalyzer>(consumerProject)
            .WithEditorConfig("root=true\n[*.cs]\ndotnet_code_quality.CR0500.allow_positional_arguments = ExternalProducer::" + id.Replace("#", "%23"))
            .WithSource("class C { static object F() => new P(1,2); }")
            .RunAsync();
    }

    [Fact]
    public async Task SameSimpleNameDifferentIdentityCannotGrantRegistration()
    {
        var first = CompileSigned("A", "[assembly: System.Reflection.AssemblyVersion(\"1.0.0.0\")] public class P { public static int M(int x,int y) => x; }");
        var second = CompileSigned("B", "[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")] public class Q {}");
        var project = BaseProject.WithReference(first).WithReference(second);
        var arguments = TestSpan.Create("(1,2)");
        var source = $$"""
            extern alias A;
            extern alias B;
            class C
            {
                static int F() => A::P.M{{arguments}};
            }
            """;

        var original = await Analyzers.For<NamedArgumentAnalyzer>(project)
            .WithSource(source)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
        var compilation = (await original.Document.Project.GetCompilationAsync())!;
        Assert.Equal(2, compilation.SourceModule.ReferencedAssemblySymbols.Count(assembly => assembly.Name == "PolicyLibrary"));
        var method = compilation.SourceModule.ReferencedAssemblySymbols
            .First(assembly => assembly.Identity.Version.Major == 1 && assembly.Name == "PolicyLibrary")
            .GetTypeByMetadataName("P")!
            .GetMembers("M")
            .Single();
        var id = DocumentationCommentId.CreateDeclarationId(method)!;

        await Fixes.NamedArguments()
            .InProject(project)
            .WithEditorConfig("root=true\n[*.cs]\ndotnet_code_quality.CR0500.allow_positional_arguments = PolicyLibrary::" + id)
            .WithSource(source)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .ExpectFixes(NamedArgumentAnalyzer.Rule, arguments, NamedArgumentCodeFixProvider.Key)
            .RunAsync();
    }

    private static MetadataReference CompileSigned(string alias, string source)
    {
        var key = (alias == "A" ? typeof(object).Assembly : typeof(Compilation).Assembly).GetName().GetPublicKey()!;
        return BaseProject
            .WithCompilationOptions(options => options.WithCryptoPublicKey(ImmutableArray.Create(key)).WithPublicSign(true))
            .CompileReference("PolicyLibrary", source)
            .WithAliases([alias]);
    }
}
