using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SpanRuntimeTests
{
    [Theory]
    [InlineData("Trim", "Length")]
    [InlineData("TrimStart", "Length")]
    [InlineData("TrimEnd", "Length")]
    [InlineData("Trim", "Equal")]
    [InlineData("TrimStart", "Equal")]
    [InlineData("TrimEnd", "Equal")]
    [InlineData("Trim", "NotEqual")]
    [InlineData("TrimStart", "Reversed")]
    [InlineData("TrimEnd", "ReversedNotEqual")]
    public async Task UnicodeUtf16AndCultureResultsMatchOriginal(string trim, string inspection)
    {
        var trimSpan = TestSpan.Create("text." + trim + "()");
        var expression = inspection switch
        {
            "Length" => trimSpan + ".Length",
            "Equal" => trimSpan + " == \"I\\0\\ud800\"",
            "NotEqual" => trimSpan + " != \"I\\0\\ud800\"",
            "Reversed" => "\"I\\0\\ud800\" == " + trimSpan,
            _ => "\"I\\0\\ud800\" != " + trimSpan,
        };
        var source = $$"""
            using System;
            using System.Globalization;
            public class C {
                static {{(inspection == "Length" ? "int" : "bool")}} Inspect(string text) => {{expression}};
                public static string Run() {
                    var original = CultureInfo.CurrentCulture;
                    try {
                        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                        string[] inputs = { "", "I\0\ud800", " I\0\ud800", "I\0\ud800 ", " I\0\ud800 ", " \t\r\n", "\u00a0I\0\ud800\u2003\u2028", "\u200bI\0\ud800\u200b", "\udfff", "İ" };
                        var result = "";
                        foreach (var value in inputs) result += Inspect(value) + ";";
                        return result;
                    } finally { CultureInfo.CurrentCulture = original; }
                }
            }
            """;

        await Fixes.Spans()
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trimSpan)
            .Fix(SpanTextAnalyzer.Rule).On(trimSpan)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("null!", "receiver;NullReferenceException")]
    [InlineData("\" a \"", "receiver;later;True")]
    [InlineData("throw new InvalidOperationException()", "receiver;InvalidOperationException")]
    public async Task ReceiverRunsOnceAndNullThrowsBeforeLaterOperand(string value, string expected)
    {
        var trim = TestSpan.Create("Receiver().Trim()");
        var source = $$"""
            using System;
            public class C {
                static string log = "";
                static string Receiver() { log += "receiver;"; {{(value.StartsWith("throw") ? value : "return " + value)}}; }
                static int Later() { log += "later;"; return 1; }
                static bool Inspect() => {{trim}}.Length == Later();
                public static string Run() { log = ""; try { var value = Inspect(); return log + value; } catch (Exception e) { return log + e.GetType().Name; } }
            }
            """;

        await Fixes.Spans()
            .WithSource(source)
            .ExpectOutput(expected)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task LazyBranchesLoopReevaluationGetterAndIndexRemainAtSelectedSite()
    {
        var first = TestSpan.Create("Value.Trim()");
        var second = TestSpan.Create("Value.Trim()");
        var third = TestSpan.Create("values[Index].Trim()");
        var source = $$"""
            public class C {
                static int calls;
                static string Value { get { calls++; return " a "; } }
                static int Index { get { calls++; return 0; } }
                static string[] values = { " a " };
                public static string Run() {
                    calls = 0;
                    bool prefix = false;
                    if (prefix && {{first}} == "a") calls += 100;
                    var unused = prefix ? {{second}}.Length : 0;
                    var total = 0;
                    for (int i = 0; i < 3; i++) total += {{third}}.Length;
                    return calls + ":" + total + ":" + unused;
                }
            }
            """;

        await Fixes.Spans()
            .WithSource(source)
            .ExpectOutput("3:3:0")
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, first)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, second)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, third)
            .Fix(SpanTextAnalyzer.Rule).On(first, second, third)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task AwaitedReceiverRemainsInCallerAndSpanStaysInSynchronousHelper()
    {
        var trim = TestSpan.Create("(await Read()).Trim()");
        var source = $$"""
            public class C {
                static async System.Threading.Tasks.Task<string> Read() { await System.Threading.Tasks.Task.Yield(); return " a "; }
                static async System.Threading.Tasks.Task<int> Inspect() { var result = {{trim}}.Length; await System.Threading.Tasks.Task.Yield(); return result; }
                public static string Run() => Inspect().GetAwaiter().GetResult().ToString();
            }
            """;

        var outcome = await Fixes.Spans()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfSpans())
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectOutput("1")
            .RunAsync();

        Assert.Contains("InspectTextLength((await Read()))", outcome.Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NullableAnnotationsAndRuntimeNullArePreserved(bool nullable)
    {
        var project = nullable
            ? Projects.CSharp12
            : Projects.CSharp12.WithNullable(NullableContextOptions.Disable);
        var trim = TestSpan.Create("text!.Trim()");
        var source = $$"""
            public class C
            {
                static int Inspect(string{{(nullable ? "?" : "")}} text)
                {
                    if (text == null) text = null!;
                    return {{trim}}.Length;
                }

                public static string Run()
                {
                    try
                    {
                        var result = Inspect(null!);
                        return result.ToString();
                    }
                    catch (System.NullReferenceException)
                    {
                        return "NRE";
                    }
                }
            }
            """;

        await Fixes.Spans()
            .InProject(project)
            .WithSource(source)
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim)
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectOutput("NRE")
            .RunAsync();
    }

    [Fact]
    public async Task WarmedPaddedStringInspectionEliminatesSelectedTrimAllocation()
    {
        var trim = TestSpan.Create("text.Trim()");
        var source = $$"""
            using System;
            public class C {
                static int Inspect(string text) => {{trim}}.Length;
                public static string Run() {
                    var text = "  a padded string for allocation measurement  ";
                    long checksum = 0;
                    for (int i = 0; i < 20000; i++) checksum += Inspect(text);
                    var start = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 20000; i++) checksum += Inspect(text);
                    var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
                    return allocated + ":" + checksum;
                }
            }
            """;

        var test = Fixes.Spans()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(SpanTextAnalyzer.Rule, trim);

        var originalOutcome = await test.RunAsync();
        var fixedOutcome = await test
            .Fix(SpanTextAnalyzer.Rule).On(trim)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var original = (await RunAsync(originalOutcome.Document)).Split(':');
        var fixedResult = (await RunAsync(fixedOutcome.Document)).Split(':');
        Assert.Equal(original[1], fixedResult[1]);
        Assert.True(long.Parse(original[0]) > 20000);
        Assert.Equal(0, long.Parse(fixedResult[0]));
        Assert.DoesNotContain("Trim()", fixedOutcome.Text);
        Assert.DoesNotContain("ToString", fixedOutcome.Text);
        Assert.DoesNotContain("=>", fixedOutcome.Text);
    }

    private static async Task<string> RunAsync(Document document)
    {
        var compilation = (await document.Project.GetCompilationAsync())!;
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        stream.Position = 0;
        var context = new AssemblyLoadContext(Guid.NewGuid().ToString(), isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            return (string)assembly.GetType("C")!.GetMethod("Run", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }
}
