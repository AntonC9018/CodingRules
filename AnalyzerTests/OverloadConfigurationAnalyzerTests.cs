using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class OverloadConfigurationAnalyzerTests : AnalyzerPolicyTests<OverloadConfigurationAnalyzer>
{
    private static readonly RoslynTestProject Project = Projects.CSharp12.WithCompilationOptions(
        options => options.WithAllowUnsafe(true));

    protected override DiagnosticDescriptor Rule => OverloadConfigurationAnalyzer.Rule;

    [Fact]
    public async Task ReportsReviewedOutputAlternativesAndAcceptsOneParameterAndUnrelatedShapes()
    {
        var findings = ConsumerFixture.Read("OverloadConfiguration", "Findings.cs");
        var outcome = await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", ConsumerFixture.Read("OverloadConfiguration", "Accepted.cs"))
            .ExpectDiagnostics(FindingMarkers.Read(findings))
            .RunAsync();

        Assert.Equal(14, outcome.Diagnostics.Length);
        Assert.All(outcome.Diagnostics, diagnostic => Assert.Contains("configuration builder", diagnostic.GetMessage()));
    }

    [Theory]
    [InlineData("void M(int input, System.IO.Stream output); void M(int source, string path);", 2)]
    [InlineData("void M(int input); void M(string input);", 0)]
    [InlineData("void M(); void M(string input);", 0)]
    [InlineData("void M(int input, int output); void M(int input, string output, int extra);", 0)]
    [InlineData("void M(int input, int output); void M(long input, string output);", 0)]
    [InlineData("static void M(int input, int output) { } void M(int input, string output);", 0)]
    [InlineData("void M<T>(int input, int output); void M<T, U>(int input, string output);", 0)]
    [InlineData("void M<T>(T input, int output); void M<U>(U input, string output);", 2)]
    [InlineData("void M<T, U>(T input, U output); void M<X, Y>(Y input, string output);", 0)]
    [InlineData("void M<T>(System.Collections.Generic.List<T[]> input, int output); void M<U>(System.Collections.Generic.List<U[]> input, string output);", 2)]
    [InlineData("void M(int input, ref int output); void M(int input, string output);", 0)]
    [InlineData("void M(in int input, int output); void M(int input, string output);", 0)]
    [InlineData("void M(in int input, ref int output); void M(in int input, ref string output);", 2)]
    [InlineData("void M(int input, out int output); void M(int input, out string output);", 2)]
    [InlineData("void M(int input, int[] output); void M(int input, params string[] output);", 0)]
    [InlineData("void M(int input, params int[] output); void M(int input, params string[] output);", 2)]
    [InlineData("void M(int input, int output = 0); void M(int input, string output);", 0)]
    [InlineData("void M(int input, int output = 0); void M(int input, string output = null!);", 2)]
    [InlineData("void M(int input = 0, int output = 0); void M(int input = 1, string output = null!);", 2)]
    [InlineData("void M(int input, [System.Runtime.InteropServices.Optional] int output); void M(int input, string output);", 0)]
    [InlineData("void M(int input, [System.Runtime.InteropServices.Optional] int output); void M(int input, string output = null!);", 0)]
    [InlineData("void M(int input, System.IO.Stream output); void M(System.Int32 input, string path);", 2)]
    [InlineData("void M(object? input, int output); void M(object input, string path);", 2)]
    public async Task EnforcesExactlyTheApprovedPairBoundary(string members, int count)
    {
        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource("interface I { " + members + " }")
            .ExpectDiagnosticCount(Rule, count)
            .RunAsync();
    }

    [Theory]
    [InlineData("(int a, int b)", "(int x, int y)", 2)]
    [InlineData("(int a, int b)", "System.ValueTuple<int, int>", 2)]
    [InlineData("System.ValueTuple<int, int>", "(int x, int y)", 2)]
    [InlineData("((int a, int b) pair, int c)", "((int x, int y) other, int z)", 2)]
    [InlineData("(int a, (int b, int c) pair)", "System.ValueTuple<int, System.ValueTuple<int, int>>", 2)]
    [InlineData("System.Collections.Generic.List<(T a, T b)[]>", "System.Collections.Generic.List<System.ValueTuple<U, U>[]>", 2)]
    [InlineData("Outer<(T a, T b)>.Nested", "Outer<System.ValueTuple<U, U>>.Nested", 2)]
    [InlineData("(int a, int b)*", "System.ValueTuple<int, int>*", 2)]
    [InlineData("delegate*<(T a, T b), void>", "delegate*<System.ValueTuple<U, U>, void>", 2)]
    [InlineData("delegate*<int, (T a, T b)>", "delegate*<int, System.ValueTuple<U, U>>", 2)]
    [InlineData("delegate*<ref (T a, T b), void>", "delegate*<System.ValueTuple<U, U>, void>", 0)]
    [InlineData("delegate* unmanaged[Cdecl]<(int a, int b), void>", "delegate* unmanaged[Stdcall]<System.ValueTuple<int, int>, void>", 0)]
    [InlineData("(T a, T b)[]", "System.ValueTuple<U, U>[,]", 0)]
    [InlineData("(int a, long b)", "(int x, int y)", 0)]
    [InlineData("(T a, T b)", "(U x, int y)", 0)]
    public async Task ComparesTupleTypesWithoutElementNamesRecursively(string input, string alternative, int count)
    {
        var source = "class Outer<T> { public class Nested { } } unsafe interface I { void Save<T>("
            + input + " input, System.IO.Stream output); void Save<U>(" + alternative + " input, string path); }";

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource(source)
            .ExpectDiagnosticCount(Rule, count)
            .RunAsync();
    }

    [Fact]
    public async Task ReportsEachMemberOnceEvenWithMultipleAlternativePeers()
    {
        var first = TestSpan.Create("Save");
        var second = TestSpan.Create("Save");
        var third = TestSpan.Create("Save");

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource($$"""
                class C
                {
                    public void {{first}}(object input, int output) { }
                    public void {{second}}(object input, string path) { }
                    public void {{third}}(object input, System.IO.Stream output) { }
                }
                """)
            .ExpectDiagnostic(Rule, first)
            .ExpectDiagnostic(Rule, second)
            .ExpectDiagnostic(Rule, third)
            .RunAsync();
    }

    [Fact]
    public async Task ResolvesPartialTypesAndReportsPartialMethodDefinitionsOnly()
    {
        var first = TestSpan.Create("Save");
        var second = TestSpan.Create("Save");

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource($$"""
                partial class C
                {
                    public partial void {{first}}<T>(T input, int output);
                    public partial void {{second}}<T>(T input, string path);
                }
                """)
            .WithAdditionalSource("Implementation.cs", """
                partial class C
                {
                    public partial void Save<T>(T input, int output) { }
                    public partial void Save<T>(T input, string path) { }
                }
                """)
            .ExpectDiagnostic(Rule, first)
            .ExpectDiagnostic(Rule, second)
            .RunAsync();
    }

    [Fact]
    public async Task ResolvesAlternativesAcrossPartialTypeFiles()
    {
        var first = TestSpan.Create("Save");
        var second = TestSpan.Create("Save");

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource($"partial class C {{ void {first}(object input, int output) {{ }} }}")
            .WithAdditionalSource("Other.cs", $"partial class C {{ void {second}(object input, string path) {{ }} }}")
            .ExpectDiagnostic(Rule, first)
            .ExpectDiagnostic(Rule, second)
            .RunAsync();
    }

    [Fact]
    public async Task GenericContainingTypesDoNotMergeUnrelatedNestedTypes()
    {
        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource("""
                class Outer<T>
                {
                    public class A { public void Save(T input, int output) { } }
                    public class B { public void Save(T input, string path) { } }
                    public class Derived : A { public void Save(T input, string path) { } }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task AppliesThePairBoundaryToInterfacesAndImplementationsIndependently()
    {
        var interfaceFirst = TestSpan.Create("Save");
        var interfaceSecond = TestSpan.Create("Save");
        var classFirst = TestSpan.Create("Save");
        var classSecond = TestSpan.Create("Save");

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource($$"""
                interface I
                {
                    void {{interfaceFirst}}(int input, int output);
                    void {{interfaceSecond}}(int input, string path);
                }
                class C : I
                {
                    public void {{classFirst}}(int input, int output) { }
                    public void {{classSecond}}(int input, string path) { }
                }
                class E : I
                {
                    void I.Save(int input, int output) { }
                    void I.Save(int input, string path) { }
                }
                """)
            .ExpectDiagnostic(Rule, interfaceFirst)
            .ExpectDiagnostic(Rule, interfaceSecond)
            .ExpectDiagnostic(Rule, classFirst)
            .ExpectDiagnostic(Rule, classSecond)
            .RunAsync();
    }

    [Theory]
    [InlineData("WidgetBuilder")]
    [InlineData("WidgetDescriptor")]
    [InlineData("WidgetConfigurator")]
    [InlineData("NodeDataBuilder<T>")]
    public async Task RecognizesDefaultBuilderSuffixes(string type)
    {
        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource("class " + type + " { void Save(int input, int output) {} void Save(int input, string output) {} }")
            .RunAsync();

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource("class C { void Save(WidgetBuilder context, int input) {} void Save(WidgetBuilder context, string input) {} } class WidgetBuilder {} ")
            .ExpectDiagnosticCount(Rule, 2)
            .RunAsync();
    }

    [Fact]
    public async Task UsesConfiguredBuilderSuffixesAsAnExactReplacement()
    {
        const string source = "class WidgetSetup { void Save(int input, int output) { } void Save(int input, string output) { } }";

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithEditorConfig("is_global = true\nbuild_property.CodingRulesBuilderSuffixes = Builder, Setup\n")
            .WithSource(source)
            .RunAsync();

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithEditorConfig("is_global = true\nbuild_property.CodingRulesBuilderSuffixes = Factory\n")
            .WithSource(source)
            .ExpectDiagnosticCount(Rule, 2)
            .RunAsync();
    }

    [Fact]
    public async Task RecognizesMarkedTypesButNotSourceDefinedSpoofs()
    {
        var markerReference = Project.CompileReference("CodingRules.Shared", """
            using System;
            [assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
            namespace CodingRules
            {
                [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
                public sealed class ConfigurationBuilderAttribute : Attribute
                {
                    public ConfigurationBuilderAttribute() { }
                }
            }
            """);

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project.WithReference(markerReference))
            .WithSource("using CodingRules; [ConfigurationBuilder] class Marked { void Save(int input, int output) { } void Save(int input, string output) { } }")
            .RunAsync();

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource("namespace CodingRules { [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct, AllowMultiple=false, Inherited=false)] public sealed class ConfigurationBuilderAttribute : System.Attribute { } } [CodingRules.ConfigurationBuilder] class Marked { void Save(int input, int output) { } void Save(int input, string output) { } }")
            .ExpectDiagnosticCount(Rule, 2)
            .RunAsync();
    }

    [Fact]
    public async Task ExcludesExtensionReceiversButKeepsOrdinaryParameterCounting()
    {
        var first = TestSpan.Create("Save");
        var second = TestSpan.Create("Save");

        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithSource($$"""
                class LessonTopicsConfig { }
                class NodeDataBuilder<T> { }
                static class Extensions
                {
                    public static void Configure(this NodeDataBuilder<LessonTopicsConfig> builder, int value) { }
                    public static void Configure(this NodeDataBuilder<LessonTopicsConfig> builder, string value) { }
                    public static void Save(this NodeDataBuilder<LessonTopicsConfig> builder, int input, int output) { }
                    public static void Save(this NodeDataBuilder<LessonTopicsConfig> builder, int input, string output) { }
                }
                class C
                {
                    public void {{first}}(object receiver, int input) { }
                    public void {{second}}(object receiver, string input) { }
                }
                """)
            .ExpectDiagnostic(Rule, first)
            .ExpectDiagnostic(Rule, second)
            .RunAsync();
    }

    [Fact]
    public async Task DoesNotInferFamiliesFromResolvedDynamicOrUnresolvedCalls()
    {
        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .AllowCompilerErrors()
            .WithSource("""
                class C
                {
                    public void Save(int input, int output) { }
                    void Use(dynamic target)
                    {
                        Save(1, 2);
                        Save(1, "unresolved");
                        target.Save(1, 2);
                        target.Save(1, "dynamic");
                        System.Console.WriteLine("{0}", 1);
                        System.Console.WriteLine("{0}", new object());
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task CountRuleConfigurationDoesNotDisableStaticOverloadRule()
    {
        var findings = ConsumerFixture.Read("OverloadConfiguration", "Findings.cs");
        var outcome = await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .WithAdditionalAnalyzers(new ContractParameterAnalyzer())
            .WithEditorConfig("root = true\n[*.cs]\ndotnet_diagnostic.CR1000.severity = none\n")
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", ConsumerFixture.Read("OverloadConfiguration", "Accepted.cs"))
            .ExpectDiagnostics(FindingMarkers.Read(findings))
            .RunAsync();

        Assert.Equal(14, outcome.Diagnostics.Length);
    }

    [Theory]
    [InlineData("void M(Missing a, int b); void M(Missing a, string b);")]
    [InlineData("void M(System.Collections.Generic.List<Missing[]> a, int b); void M(System.Collections.Generic.List<Missing[]> a, string b);")]
    [InlineData("void M(int a, Missing[] b); void M(int a, string b);")]
    [InlineData("class Outer<T> { public class Nested { } } void M(Outer<Missing>.Nested a, int b); void M(Outer<Missing>.Nested a, string b);")]
    [InlineData("void M(int a, int b); void M(int a, string b, );")]
    public async Task SkipsUnresolvedOrMalformedSignatures(string members)
    {
        await Analyzers.For<OverloadConfigurationAnalyzer>(Project)
            .AllowCompilerErrors()
            .WithSource("interface I { " + members + " }")
            .RunAsync();
    }

    protected override PolicyFinding Finding(string typeName)
    {
        var first = TestSpan.Create("M");
        var second = TestSpan.Create("M");
        return new PolicyFinding(
            $"interface {typeName} {{ void {first}(int a, int b); void {second}(int a, string b); }}",
            first,
            second);
    }
}
