using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NamedArgumentClassificationTests
{
    [Theory]
    [InlineData("delegate*<(int x,int y),void>", "delegate*<(int a,int b),void>", true)]
    [InlineData("delegate*<(int x,int y)>", "delegate*<(int a,int b)>", true)]
    [InlineData("delegate*<ref (int x,int y),ref (int x,int y)>", "delegate*<ref (int a,int b),ref (int a,int b)>", true)]
    [InlineData("delegate* unmanaged[Cdecl]<(int x,int y),void>", "delegate* unmanaged[Cdecl]<(int a,int b),void>", true)]
    [InlineData("delegate*<delegate*<(int x,int y),void>,void>", "delegate*<delegate*<(int a,int b),void>,void>", true)]
    [InlineData("delegate*<(int x,int y),void>", "delegate* unmanaged[Cdecl]<(int a,int b),void>", false)]
    [InlineData("delegate* unmanaged[Cdecl]<(int x,int y),void>", "delegate* unmanaged[Stdcall]<(int a,int b),void>", false)]
    [InlineData("delegate*<ref (int x,int y),void>", "delegate*<in (int a,int b),void>", false)]
    [InlineData("delegate*<ref (int x,int y)>", "delegate*<ref readonly (int a,int b)>", false)]
    [InlineData("delegate*<(int x,int y),int>", "delegate*<(int a,int b),long>", false)]
    public async Task FunctionPointerSignaturesIgnoreOnlyTupleLabels(string first, string second, bool positive)
    {
        var unsafeProject = Projects.WithAttributes.WithCompilationOptions(options => options.WithAllowUnsafe(true));
        var source = "unsafe class C { static void M(" + first + " first," + second
            + " second) {} static void F() => M(default,default); }";
        if (!positive)
        {
            await Analyzers.For<NamedArgumentAnalyzer>(unsafeProject).WithSource(source).RunAsync();
            return;
        }

        var arguments = TestSpan.Create("(default,default)");
        var outcome = await FixCall(source.Mark(arguments), arguments, unsafeProject)
            .ExpectNoDiagnostics()
            .RunAsync();
        Assert.Contains("M(first: default,second: default)", outcome.Text);
    }

    [Theory]
    [InlineData("M(1, 2)", "M(first: 1, second: 2)")]
    [InlineData("M(first, second)", "M(first: first, second: second)")]
    [InlineData("M(first: 1, 2)", "M(first: 1, second: 2)")]
    [InlineData("M(second: 2, first: 1)", null)]
    [InlineData("M(1)", null)]
    public async Task SuppliedDistinctParameters(string call, string? expected)
    {
        var source = "class C { static int M(int first, int second = 0) => first + second; static int F(int first, int second) => " + call + "; }";
        if (expected is null)
        {
            await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes).WithSource(source).RunAsync();
            return;
        }

        var arguments = TestSpan.Create(call.Substring(call.IndexOf('(')));
        var outcome = await FixCall(source.Mark(arguments), arguments)
            .ExpectNoDiagnostics()
            .RunAsync();
        Assert.Contains(expected, outcome.Text);
    }

    [Theory]
    [InlineData("static int M(int first, long second) => 0;", "M(1, 2)", false)]
    [InlineData("static int M<T,U>(T first, U second) => 0;", "M(1, 2)", true)]
    [InlineData("static int M(string? first, string second) => 0;", "M(null, \"x\")", true)]
    [InlineData("static int M((int x,int y) first, (int a,int b) second) => 0;", "M((1,2), (3,4))", true)]
    [InlineData("static int M(System.Collections.Generic.List<(int x,int y)> first, System.Collections.Generic.List<(int a,int b)> second) => 0;", "M(new System.Collections.Generic.List<(int,int)>(), new System.Collections.Generic.List<(int,int)>())", true)]
    [InlineData("static int M((int x,int y)[] first, (int a,int b)[] second) => 0;", "M(new (int,int)[0], new (int,int)[0])", true)]
    [InlineData("static int M((int x,int y)[] first, (int a,int b)[,] second) => 0;", "M(new (int,int)[0], new (int,int)[0,0])", false)]
    [InlineData("static int M(int first, int? second) => 0;", "M(1, 2)", false)]
    [InlineData("static int M(int first, params int[] rest) => 0;", "M(1, 2, 3)", false)]
    [InlineData("static int M(int first, int second, params string[] rest) => 0;", "M(1, 2, \"a\", \"b\")", true)]
    [InlineData("static int M(int[] first, params int[] rest) => 0;", "M(new int[0], new int[0])", true)]
    public async Task ConstructedTypesAndParams(string declaration, string call, bool positive)
    {
        var source = "class C { " + declaration + " static int F() => " + call + "; }";
        if (!positive)
        {
            await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes).WithSource(source).RunAsync();
            return;
        }

        var arguments = TestSpan.Create(call.Substring(call.IndexOf('(')));
        await FixCall(source.Mark(arguments), arguments).RunAsync();
    }

    [Fact]
    public async Task NamesCannotEnableRemappedOverload()
    {
        await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithSource("""
                class V { public static implicit operator V(int value) => new(); public static implicit operator V(bool value) => new(); }
                class C { static string M(V x,V y) => "original"; static string M(bool y,int x) => "swapped"; static string F() => M(1,true); }
                """)
            .RunAsync();
    }

    [Theory]
    [InlineData("int", false)]
    [InlineData("long", true)]
    public async Task ConstructedContainingTypesRemainDistinct(string firstOuter, bool positive)
    {
        var source = "class Outer<T> { public class Inner<U> {} } class C { static int M(Outer<" + firstOuter
            + ">.Inner<(int x,int y)> first, Outer<long>.Inner<(int a,int b)> second) => 0; static int F() => M(new Outer<"
            + firstOuter + ">.Inner<(int,int)>(),new Outer<long>.Inner<(int,int)>()); }";
        if (!positive)
        {
            await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes).WithSource(source).RunAsync();
            return;
        }

        var arguments = TestSpan.Create("(new Outer<" + firstOuter + ">.Inner<(int,int)>(),new Outer<long>.Inner<(int,int)>())");
        await FixCall(source.Mark(arguments), arguments).RunAsync();
    }

    [Theory]
    [InlineData("System.Math.Max(1,2)")]
    [InlineData("System.MathF.Min(1f,2f)")]
    [InlineData("string.Equals(\"a\",\"b\")")]
    [InlineData("string.Equals(\"a\",\"b\",System.StringComparison.Ordinal)")]
    [InlineData("\"a\".Replace('a','b')")]
    [InlineData("\"a\".Replace(\"a\",\"b\")")]
    [InlineData("\"a\".Replace(\"a\",\"b\",System.StringComparison.Ordinal)")]
    [InlineData("\"a\".Replace(\"a\",\"b\",true,System.Globalization.CultureInfo.InvariantCulture)")]
    [InlineData("System.IO.Path.Combine(\"a\",\"b\",\"c\",\"d\")")]
    [InlineData("string.Concat(\"a\",\"b\")")]
    [InlineData("System.Nullable.Compare<int>(1,2)")]
    public async Task ExactFrameworkExceptions(string call)
    {
        await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithSource("class C { static object F() => " + call + "; }")
            .RunAsync();
    }

    [Theory]
    [InlineData("System.IO.Path.GetRelativePath(\"a\",\"b\")")]
    [InlineData("System.Math.Clamp(1,2,3)")]
    [InlineData("System.Text.Encoding.UTF8.GetString(new byte[4],1,2)")]
    [InlineData("Xunit.Assert.Equal(\"a\",\"b\")")]
    [InlineData("Math.Max(1,2)")]
    [InlineData("Path.Combine(\"a\",\"b\")")]
    [InlineData("Other.Replace('a','b')")]
    public async Task NoGuessedExceptions(string call)
    {
        var arguments = TestSpan.Create(call.Substring(call.IndexOf('(')));
        var source = $$"""
            static class Math { public static int Max(int a,int b) => a; }
            static class Path { public static string Combine(string a,string b) => a; }
            static class Other { public static char Replace(char a,char b) => a; public static bool Equals(string a,string b) => false; }
            class C { static void F() { {{call}}; } }
            """;

        await FixCall(source.Mark(arguments), arguments).RunAsync();
    }

    [Fact]
    public async Task OldLanguageCompletesLaterArgumentsWithoutChangingExpressions()
    {
        var arguments = TestSpan.Create("(/*a*/1, /*b*/2, /*c*/\"tail\")");
        var project = Projects.WithAttributes
            .WithLanguageVersion(LanguageVersion.CSharp7_1)
            .WithNullable(NullableContextOptions.Disable);
        var outcome = await FixCall(
                $$"""
                class C
                {
                    static int M(int @event, int second, string tail) => 0;
                    static int F() => M{{arguments}};
                }
                """,
                arguments,
                project)
            .RunAsync();
        Assert.Contains("M(/*a*/@event: 1, /*b*/second: 2, /*c*/tail: \"tail\")", outcome.Text);
    }

    private static CodeFixChain<DefaultVerifier> FixCall(string source, TestSpan arguments, RoslynTestProject? project = null)
    {
        var builder = Fixes.NamedArguments();
        if (project is not null)
        {
            builder = builder.InProject(project);
        }

        return builder
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles();
    }
}
