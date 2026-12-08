using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SentinelRewriteTests
{
    [Theory]
    [InlineData("ref int alias = ref value; alias = -2;")]
    [InlineData("ref int alias = ref value; ref int second = ref alias; second = -2;")]
    [InlineData("int other = 0; ref int alias = ref other; alias = ref value; alias = -2;")]
    public async Task RefAliasMutationCannotCertifyOrRewriteOriginalLocal(string mutation)
    {
        var source = $$"""
            public class C {
                private static int Absent(string text) { var index = text.IndexOf('x'); if (index >= 0) throw new System.Exception(); return -1; }
                private static int Forward() { var value = Absent(""); {{mutation}} return value; }
                public static string Run() => Forward().ToString();
            }
            """;

        await Analyze(source)
            .ExpectOutput("-2")
            .RunAsync();
    }

    [Theory]
    [InlineData("ref readonly int alias = ref value; return value;")]
    [InlineData("ref int alias = ref value; return alias;")]
    [InlineData("return Read(ref value);")]
    public async Task RefExposureAndRefLocalProvenanceRemainUnknown(string statements)
    {
        var source = "class C { private static ref int Read(ref int value) => ref value; private static int Search() => \"abc\".IndexOf('x'); public static int Forward() { var value = Search(); "
            + statements
            + " } }";

        await Analyze(source).RunAsync();
    }

    [Theory]
    [InlineData("{ return Absent(Argument()); }", "", "argument;search;-1")]
    [InlineData("=> Absent(Argument());", "", "argument;search;-1")]
    [InlineData("{ return ((int)(Absent(Argument()))); }", "", "argument;search;-1")]
    [InlineData("{ return Absent(Argument()); }", "x", "argument;search;throw")]
    [InlineData("=> Absent(Argument());", "x", "argument;search;throw")]
    [InlineData("{ return Absent(Argument()); }", "null", "argument;search;throw")]
    public async Task SentinelOnlyInvocationIsStagedAndPreservesExceptions(string body, string input, string expected)
    {
        var argument = input == "null" ? "null!" : "\"" + input + "\"";
        var source = $$"""
            public class C {
                static string log = "";
                static string Argument() { log += "argument;"; return {{argument}}; }
                private static int Absent(string text) { log += "search;"; var index = text.IndexOf('x'); if (index >= 0) throw new System.Exception(); return -1; }
                private static int Forward() {{body}}
                public static string Run() { log = ""; try { var value = Forward(); return log + value; } catch { return log + "throw"; } }
            }
            """;

        var outcome = await Fixes.Sentinels()
            .WithSource(source)
            .ExpectOutput(expected)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("int sentinelResult =", outcome.Text);
    }

    [Theory]
    [InlineData("", -1, false)]
    [InlineData("x", 0, false)]
    [InlineData("abx", 2, false)]
    [InlineData("x", 0, true)]
    public async Task RuntimePreservesSingleEvaluationOrderOutcomesAndExceptions(string text, int expected, bool throws)
    {
        var call = TestSpan.Create("Receiver().Search(Argument())");
        var expectedOutput = throws
            ? "before;receiver;argument;throw"
            : "before;receiver;argument;search;" + expected;
        var source = $$"""
            using System;
            public class C {
                static string log = "";
                static C Receiver() { log += "receiver;"; return new C(); }
                static string Argument() { log += "argument;"; if ({{throws.ToString().ToLowerInvariant()}}) throw new Exception(); return "{{text}}"; }
                private int Search(string value) { log += "search;"; return value.IndexOf('x'); }
                private static int Forward() { log += "before;"; return {{call}}; }
                public static string Run() { log = ""; try { var value = Forward(); return log + value; } catch { return log + "throw"; } }
            }
            """;

        await Fixes.Sentinels()
            .WithSource(source)
            .ExpectOutput(expectedOutput)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, call)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule).On(call)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task SavedLocalUsesExistingEvaluationAndSentinelOnlyArmUsesLiteral()
    {
        var reported = TestSpan.Create("value");
        var source = $$"""
            class C
            {
                private int Search() => "abc".IndexOf('x');
                private int Forward()
                {
                    var value = Search();
                    if (value == -1) return {{reported}};
                    return value;
                }
            }
            """;

        var outcome = await FixForwardAsync(source, reported);
        Assert.Contains("if (value == -1) return -1;", outcome.Text);
        Assert.Equal(1, outcome.Text.Split("Search();").Length - 1);
    }

    [Fact]
    public async Task SourceBoundariesLocalFunctionsAndMultiHopSummarySurviveFixes()
    {
        var search = TestSpan.Create("Search()");
        var middle = TestSpan.Create("Middle()");
        var local = TestSpan.Create("Local()");
        var source = $$"""
            class C
            {
                private static int Search() => "abc".IndexOf('x');
                private static int Middle() => {{search}};
                private static int Forward()
                {
                    int Local() => {{middle}};
                    return {{local}};
                }
            }
            """;

        await Fixes.Sentinels()
            .WithSource(source)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, search)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, middle)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, local)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule).On(search, middle, local)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("private int Forward() => Search(); static void Next() { Observe(); } static void Observe([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) {}")]
    [InlineData("private int Forward() => Search(); public int this[int index, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0] => line; private int Next() => this[0];")]
    [InlineData("private int Forward() => Search(); [A] class Next {} class A : System.Attribute { public A([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) {} }")]
    [InlineData("private int Forward() => Search(); class Base { public Base([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) {} } class Next : Base { public Next() : base() {} }")]
    public async Task AllLaterImplicitCallerConstantsExcludeActions(string members)
    {
        await Analyze("class C { private int Search() => \"abc\".IndexOf('x'); " + members + " }").RunAsync();
    }

    [Fact]
    public async Task ExplicitCallerConstantsAndCheckedContextArePreserved()
    {
        var call = TestSpan.Create("Search(line: 42)");
        var source = $$"""
            class C
            {
                private int Search([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => "abc".IndexOf('x');
                private int Forward()
                {
                    checked { return {{call}}; }
                }
            }
            """;

        var outcome = await FixForwardAsync(source, call);
        Assert.Contains("Search(line: 42)", outcome.Text);
        Assert.Contains("checked", outcome.Text);
    }

    [Theory]
    [InlineData("private int Forward() { return Search(/* preserve */); }")]
    [InlineData("private int Forward() {\n#if DEBUG\nreturn Search();\n#else\nreturn 0;\n#endif\n}")]
    [InlineData("static System.Linq.Expressions.Expression<System.Func<int>> expr = () => Search();")]
    [InlineData("private int Forward() { label: return Search(); }")]
    [InlineData("private int Forward() => Search() + 0;")]
    public async Task UnsafeOrUnsupportedRewriteShapesAreSkipped(string member)
    {
        await Analyze("class C { private static int Search() => \"abc\".IndexOf('x'); " + member + " }").RunAsync();
    }

    [Fact]
    public async Task TriviaFreshNamesAndEditorconfigSurviveSaving()
    {
        var call = TestSpan.Create("Search()");
        var source = $$"""
            class C { private int Search() => "abc".IndexOf('x'); private int Forward() { int sentinelResult = 0; System.Console.WriteLine(sentinelResult);
            // before
            return {{call}}; // after
            } }
            """;

        var outcome = await FixForwardAsync(
            source,
            call,
            test => test
                .WithOption("indent_style", "space")
                .WithOption("indent_size", "2"));
        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var locals = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Select(variable => variable.Identifier.ValueText)
            .ToArray();
        Assert.Contains("sentinelResult", locals);
        Assert.Equal(2, locals.Distinct().Count());
        Assert.Contains("// before", outcome.Text);
        Assert.Contains("// after", outcome.Text);
    }

    [Theory]
    [InlineData("private int Forward() => /* stage */ Search(); // after\n")]
    [InlineData("private int Forward() { return /* stage */ Search(); } // after\n")]
    public async Task ReturnAndArrowExteriorCommentsSurvive(string member)
    {
        var call = TestSpan.Create("Search()");
        var source = "class C { private int Search() => \"abc\".IndexOf('x'); " + member.Mark(call) + " }";

        var outcome = await FixForwardAsync(source, call);
        Assert.Contains("/* stage */", outcome.Text);
        Assert.Contains("// after", outcome.Text);
        Assert.DoesNotContain("\r\n", outcome.Text);
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task FixAllCrossDocumentCalleeFirstAndIdempotent(FixAllScope scope)
    {
        var main = new SentinelGroup("C");
        var secondOther = TestSpan.Create("Middle()");
        var secondSource = $"partial class C {{ private int Other() => {secondOther}; }}";
        var other = new SentinelGroup("D");
        TestSpan[] outOfScopeForward = scope switch
        {
            FixAllScope.Document => [secondOther, .. other.ForwardSpans],
            FixAllScope.Project => [.. other.ForwardSpans],
            _ => [],
        };

        var fixedAll = Fixes.Sentinels()
            .WithSource(main.Source)
            .WithAdditionalSource("Second.cs", secondSource)
            .WithAdditionalProject("Other.cs", other.Source)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule, PrimitiveSentinelCodeFixProvider.Key).OnAll(scope)
            .ExpectCompiles()
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, main.Api)
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ApiRule, other.Api);

        await outOfScopeForward
            .Aggregate(fixedAll, (chain, span) => chain.ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, span))
            .RunAsync();
    }

    private static AnalyzerTestBuilder<PrimitiveSentinelAnalyzer, DefaultVerifier> Analyze(string source)
    {
        return Analyzers.For<PrimitiveSentinelAnalyzer>(Projects.Preview).WithSource(source);
    }

    private static async Task<TestOutcome> FixForwardAsync(
        string source,
        TestSpan span,
        Func<
            CodeFixTestBuilder<PrimitiveSentinelAnalyzer, PrimitiveSentinelCodeFixProvider, DefaultVerifier>,
            CodeFixTestBuilder<PrimitiveSentinelAnalyzer, PrimitiveSentinelCodeFixProvider, DefaultVerifier>>? configure = null)
    {
        var test = Fixes.Sentinels().WithSource(source);
        if (configure is not null)
        {
            test = configure(test);
        }

        return await test
            .ExpectDiagnostic(PrimitiveSentinelAnalyzer.ForwardRule, span)
            .Fix(PrimitiveSentinelAnalyzer.ForwardRule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    private sealed class SentinelGroup
    {
        private readonly TestSpan middleSearch = TestSpan.Create("Search()");
        private readonly TestSpan forwardMiddle = TestSpan.Create("Middle()");

        public SentinelGroup(string typeName)
        {
            Api = TestSpan.Create("int");
            Source = $$"""
                partial class {{typeName}}
                {
                    private static int Search() => "abc".IndexOf('x');
                    private static int Middle() => {{middleSearch}};
                    private static int Forward() => {{forwardMiddle}};
                    public {{Api}} Api() => Search();
                }
                """;
            ForwardSpans = [middleSearch, forwardMiddle];
        }

        public string Source { get; }

        public TestSpan Api { get; }

        public TestSpan[] ForwardSpans { get; }
    }
}
