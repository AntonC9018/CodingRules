using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NamedArgumentSafetyTests
{
    [Theory]
    [InlineData("typeof(G<>)")]
    [InlineData("typeof(G<,>)")]
    [InlineData("typeof(Outer<>.Inner<>)")]
    [InlineData("typeof(G<int>)")]
    public async Task TypeArgumentsPreserveUnboundGenericDefinitions(string type)
    {
        var arguments = TestSpan.Create($"({type}, typeof(string))");
        var outcome = await Fixes.NamedArguments()
            .WithSource($$"""
                class G<T> {}
                class G<T, U> {}
                class Outer<T> { public class Inner<U> {} }
                class C
                {
                    static string M(System.Type first, System.Type second) =>
                        first.ToString() + "|" + second.ToString();
                    public static string Run() => M{{arguments}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("M(first: " + type + ", second: typeof(string))", outcome.Text);
    }

    [Theory]
    [InlineData("static void M(int x,int y,[System.Runtime.CompilerServices.CallerLineNumber] int line=0) {} static void F() { M(1,2); }")]
    [InlineData("static void Observe(int x,[System.Runtime.CompilerServices.CallerArgumentExpression(\"x\")] string? text=null) {} static int M(int x,int y) => x; static void F() { Observe(M(1,2)); }")]
    [InlineData("static void Observe([System.Runtime.CompilerServices.CallerLineNumber] int line=0) {} static void M(int x,int y) {} static void F() { M(1,2); } static void G() { Observe(); }")]
    [InlineData("class B { public B(int x,[System.Runtime.CompilerServices.CallerArgumentExpression(\"x\")] string? text=null) {} } class D : B { public D() : base(M(1,2)) {} } static int M(int x,int y) => x;")]
    [InlineData("public int this[int x,[System.Runtime.CompilerServices.CallerArgumentExpression(\"x\")] string? text=null] => x; static int M(int x,int y) => x; static int F(C c) => c[M(1,2)];")]
    [InlineData("public int this[int x,[System.Runtime.CompilerServices.CallerLineNumber] int line=0] => x; static void M(int x,int y) {} static void F() { M(1,2); } static int G(C c) => c[1];")]
    public async Task ActualImplicitObserversExcludeAffectedAndLaterSites(string members)
    {
        await Analyzers.For<NamedArgumentAnalyzer>(Projects.Preview)
            .WithSource("class C { " + members + " }")
            .RunAsync();
    }

    [Fact]
    public async Task AttributeDefaultsAreObservers()
    {
        await Analyzers.For<NamedArgumentAnalyzer>(Projects.Preview)
            .WithSource("""
                class A : System.Attribute
                {
                    public A(int x, int y, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) { }
                }

                [A(1, 2)]
                class C { }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task EarlierObserverAndExplicitDefaultsRemainSupported()
    {
        var arguments = TestSpan.Create("(1, 2, line: 42)");
        await Fixes.NamedArguments()
            .WithSource($$"""
                class C
                {
                    static void Observe([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) { }
                    static void M(int x, int y, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) { }
                    static void F()
                    {
                        Observe();
                        M{{arguments}};
                    }
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(arguments)
            .ExpectCompiles()
            .RunAsync();
    }

    [Fact]
    public async Task RuntimeRetainsSideEffectsConversionsRefMutationAndConstructorOrder()
    {
        var baseArguments = TestSpan.Create("(Get(1), Get(2))");
        var callArguments = TestSpan.Create("(ref value, out var output)");
        await Fixes.NamedArguments()
            .WithSource($$"""
                using System;
                class V
                {
                    public int Value;
                    public static implicit operator V(int x) { C.Log += "convert" + x + ";"; return new V { Value = x }; }
                }
                class B { public B(V first, V second) { C.Log += "base;"; } }
                class C : B
                {
                    public static string Log = "";
                    public C() : base{{baseArguments}} { Log += "ctor;"; }
                    static int Get(int n) { Log += "get" + n + ";"; return n; }
                    static void M(ref int first, out int second) { first++; second = first; Log += "mutate;"; }
                    public static string Run() { new C(); int value = 3; M{{callArguments}}; return Log + value + ":" + output; }
                }
                """)
            .ExpectOutput("get1;convert1;get2;convert2;base;ctor;mutate;4:4")
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, baseArguments)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, callArguments)
            .Fix(NamedArgumentAnalyzer.Rule).On(baseArguments, callArguments)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
