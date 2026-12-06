using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionRuntimeTests
{
    public static IEnumerable<object[]> EvaluationSites()
    {
        var common = "static string trace = \"\"; static int count; static bool A() { trace += \"A\"; return true; } static bool B() { trace += \"B\"; return true; } static bool D() { trace += \"D\"; return true; }";
        var samples = new[]
        {
            "static bool Test() { return A() && B() && D(); } public static string Run() { return Test() + trace; }",
            "static bool Test() { lock(new object()) { return A() && B() && D(); } } public static string Run() { return Test() + trace; }",
            "static bool Test() => A() && B() && D(); public static string Run() { return Test() + trace; }",
            "static bool P => A() && B() && D(); public static string Run() { return P + trace; }",
            "static bool P { get => A() && B() && D(); } public static string Run() { return P + trace; }",
            "public static string Run() { bool Local() => A() && B() && D(); trace += \"created\"; return Local() + trace; }",
            "public static string Run() { System.Func<bool> f = static () => A() && B() && D(); trace += \"created\"; trace += f(); trace += f(); return trace; }",
        };
        foreach (var sample in samples)
        {
            yield return new object[] { "public class C { " + common + sample + " }", true };
        }

        var extraction = new[]
        {
            "public static string Run() { if (A() && B() && D()) trace += \"work\"; return trace; }",
            "public static string Run() { var ok = A() && B() && D(); return trace + ok; }",
            "public static string Run() { bool ok = false; ok = A() && B() && D(); return trace + ok; }",
            "static void Use(bool value) { trace += \"use\" + value; } public static string Run() { Use(A() && B() && D()); return trace; }",
            "C(bool value) { trace += \"new\" + value; } public static string Run() { var c = new C(A() && B() && D()); return trace; }",
            "static int Left() { trace += \"left\"; return 1; } static int Right() { trace += \"right\"; return 2; } public static string Run() { var value = (A() && B() && D()) ? Left() : Right(); return trace + value; }",
            "public static string Run() { while (count++ < 2 && B() && D()) { trace += \"body\"; continue; } return trace + count; }",
            "public static string Run() { for (int i = 0; i < 3 && B() && D(); i++) { trace += i; continue; } return trace; }",
            "public static string Run() { do { trace += \"body\"; } while (count++ < 2 && B() && D()); return trace + count; }",
            "static bool[] data = new bool[1]; static bool[] Target() { trace += \"target\"; return data; } static int Index() { trace += \"index\"; return 0; } public static string Run() { Target()[Index()] = A() && B() && D(); return trace + data[0]; }",
            "static void ThrowInner() { try { trace += \"throw\"; throw new System.Exception(\"value\"); } finally { trace += \"finally\"; } } public static string Run() { try { ThrowInner(); } catch(System.Exception e) when(e.Message.Length > 0 && B() && D()) { trace += \"caught\"; } catch { trace += \"fallback\"; } return trace; }",
            "public static string Run() { object value = 2; switch(value) { case int n when n > 0 && B() && D(): trace += n; break; default: trace += \"fallback\"; break; } return trace; }",
            "static int Test(object value) => value switch { int n when n > 0 && B() && D() => n, _ => 0 }; public static string Run() { trace += Test(2); trace += Test(\"none\"); return trace; }",
            "public static string Run() { do { trace += \"body\"; continue; } while (count++ < 2 && B() && D()); return trace + count; }",
            "public static string Run() { bool outer = false; var value = outer ? ((A() && B() && D()) ? 1 : 2) : 0; return trace + value; }",
        };
        foreach (var sample in extraction)
        {
            yield return new object[] { "public class C { " + common + sample + " }", false };
        }
    }

    [Theory]
    [MemberData(nameof(EvaluationSites))]
    public async Task FixRetainsObservableHostTrace(string source, bool both)
    {
        var rule = source.Contains("count++", StringComparison.Ordinal)
            ? InlineConditionAnalyzer.OperationsRule
            : InlineConditionAnalyzer.ExcessRule;
        await VerifyObservableFix(source, rule, span: null, both);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, false, true)]
    public async Task MixedTreePreservesGroupingShortCircuitAndExceptions(bool a, bool b, bool c, bool throwing)
    {
        var condition = TestSpan.Create("(A() && B()) || D()");
        var source = $$"""
            public class C
            {
                static string trace = "";
                static bool A() { trace += "A"; return {{a.ToString().ToLowerInvariant()}}; }
                static bool B() { trace += "B"; {{(throwing ? "throw new System.Exception();" : "return " + b.ToString().ToLowerInvariant() + ";")}} }
                static bool D() { trace += "D"; return {{c.ToString().ToLowerInvariant()}}; }
                public static string Run()
                {
                    try { if ({{condition}}) trace += "true"; else trace += "false"; }
                    catch { trace += "throw"; }
                    return trace;
                }
            }
            """;
        await VerifyObservableFix(source, InlineConditionAnalyzer.MixedRule, condition, both: false);
    }

    [Fact]
    public async Task LeadingMutationIsHoistedBeforeItsIf()
    {
        var condition = TestSpan.Create("++count > 0 && ready");
        var source = "public class C { public static string Run() { int count = 0; bool ready = true; if ("
            + condition + ") count += 10; return count.ToString(); } }";
        var outcome = await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectFixes(InlineConditionAnalyzer.OperationsRule, condition, InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("++count;", outcome.Text);
        Assert.Contains("if (count > 0 && ready)", outcome.Text);
        Assert.DoesNotContain("TODO_", outcome.Text);
    }

    [Theory]
    [InlineData("new byte[0]")]
    [InlineData("new byte[] { 0xEF }")]
    [InlineData("new byte[] { 0xEF, 0xBB, 0xBF }")]
    public async Task BomReadsOnlyAvailableBytes(string bytes)
    {
        var condition = TestSpan.Create("bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF");
        var source = "public class C { public static string Run() { var bytes = " + bytes + "; var hasBom = "
            + condition + "; return hasBom.ToString(); } }";
        await VerifyObservableFix(source, InlineConditionAnalyzer.ExcessRule, condition, both: false);
    }

    [Theory]
    [InlineData("static bool Flag = A() && B() && D();", "Flag")]
    [InlineData("static bool P { get; } = A() && B() && D();", "P")]
    [InlineData("bool Flag = A() && B() && D();", "new C().Flag")]
    [InlineData("bool P { get; } = A() && B() && D();", "new C().P")]
    public async Task MemberInitializationRetainsDeclarationOrder(string member, string read)
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = "public class C { static string trace = \"\"; static bool Log(string name) { trace += name; return true; } static bool A()=>Log(\"A\"); static bool B()=>Log(\"B\"); static bool D()=>Log(\"D\"); static bool Before = Log(\"before\"); "
            + member.Mark(condition) + " static bool After = Log(\"after\"); public static string Run() { var value = "
            + read + "; return trace + value; } }";
        await VerifyObservableFix(source, InlineConditionAnalyzer.ExcessRule, condition, both: false);
    }

    [Fact]
    public async Task ArgumentExpansionRetainsReceiverConversionAndOperandOrder()
    {
        var condition = TestSpan.Create("A() && B() && D()");
        var source = $$"""
            public class C
            {
                static string trace = "";
                class Box { }
                struct Token { public static implicit operator Box(Token token) { trace += "convert"; return new Box(); } }
                static C Receiver() { trace += "receiver"; return new C(); }
                static Token Earlier() { trace += "earlier"; return new Token(); }
                static int Later() { trace += "later"; return 1; }
                static bool A() { trace += "A"; return true; }
                static bool B() { trace += "B"; return false; }
                static bool D() { trace += "D"; return true; }
                void Use(Box earlier, bool flag, int later) { trace += "use"; }
                public static string Run() { Receiver().Use(Earlier(), {{condition}}, Later()); return trace; }
            }
            """;
        await VerifyObservableFix(source, InlineConditionAnalyzer.ExcessRule, condition, both: false);
    }

    [Theory]
    [InlineData("checked")]
    [InlineData("unchecked")]
    public async Task HelperRetainsLexicalOverflowContext(string context)
    {
        var condition = TestSpan.Create("value + 1 > 0 && a && b && a");
        var source = "public class C { public static string Run() { int value = int.MaxValue; bool a = true, b = true; try { "
            + context + " { if(" + condition + ") return \"true\"; } } catch(System.OverflowException) { return \"overflow\"; } return \"false\"; } }";
        await VerifyObservableFix(source, InlineConditionAnalyzer.ExcessRule, condition, both: false);
    }

    private static async Task VerifyObservableFix(
        string source,
        DiagnosticDescriptor rule,
        TestSpan? span,
        bool both)
    {
        string[] expectedFixes = both
            ? [InlineConditionCodeFixProvider.ExtractKey, InlineConditionCodeFixProvider.ExpandKey]
            : [InlineConditionCodeFixProvider.ExtractKey];

        var builder = Fixes.InlineConditions().WithSource(source);
        var test = (span is null
            ? builder.ExpectDiagnostic(rule)
            : builder.ExpectDiagnostic(rule, span))
            .ExpectFixes(rule, span, expectedFixes);

        foreach (var key in expectedFixes)
        {
            var selection = test.Fix(rule, key);
            var chain = span is null ? selection.OnSingle() : selection.On(span);
            await chain
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();
        }
    }
}
