using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class CompoundPredicateRuntimeTests
{
    [Theory]
    [InlineData("A() && B() && Nested()")]
    [InlineData("A() || B() || Nested()")]
    [InlineData("A() && (B() || Nested())")]
    [InlineData("(A() || B()) && Nested()")]
    [InlineData("(A() && B()) || Nested()")]
    [InlineData("(A() && B()) || (CValue() && Nested())")]
    [InlineData("!(A() && (B() || Nested()))")]
    public async Task EveryTruthCombinationRetainsExactShortCircuitTrace(string expression)
    {
        // Keep a real nested predicate at the tested site instead of hiding it
        // behind a test helper, which would change the diagnostic's contract.
        var predicate = TestSpan.Create("id => " + expression.Replace("Nested()", "new[] { 2 }.Any(p => Value(p))"));
        var source = $$"""
            using System;
            using System.Linq;
            using System.Collections.Generic;
            class C
            {
                static List<string> trace = new();
                static int bits;
                static bool A() { trace.Add("a"); return (bits & 1) != 0; }
                static bool B() { trace.Add("b"); return (bits & 2) != 0; }
                static bool CValue() { trace.Add("c"); return (bits & 4) != 0; }
                static bool Value(int value) { trace.Add("value" + value); return (bits & 8) != 0; }
                public static string Run()
                {
                    trace.Clear();
                    for (bits = 0; bits < 16; bits++)
                    {
                        trace.Add("case" + bits);
                        var result = new[] { 1 }.Any({{predicate}});
                        trace.Add(result.ToString());
                    }
                    return string.Join("|", trace);
                }
            }
            """;
        await Same(source, predicate);
    }

    [Fact]
    public async Task DeferredIndexedEnumerationCaptureExceptionsAndDisposalArePreserved()
    {
        var predicate = TestSpan.Create("(id, index) => index > 0 && Source(\"inner\").Any(p => Check(p))");
        var source = $$"""
            using System;
            using System.Linq;
            using System.Collections.Generic;
            class C
            {
                static List<string> trace = new();
                static int capture;
                static IEnumerable<int> Source(string name)
                {
                    try { trace.Add("start:" + name); yield return 0; yield return 1; yield return 2; }
                    finally { trace.Add("dispose:" + name); }
                }
                static bool Check(int value)
                {
                    trace.Add("check:" + value + ":" + capture);
                    if (value == 2) { throw new InvalidOperationException(); }
                    return value == capture;
                }
                public static string Run()
                {
                    trace.Clear(); capture = 0;
                    var query = Source("outer").Where({{predicate}});
                    trace.Add("constructed"); capture = 1;
                    using (var iterator = query.GetEnumerator())
                    {
                        trace.Add("iterator"); iterator.MoveNext(); trace.Add(iterator.Current.ToString());
                    }
                    capture = 3;
                    try { foreach (var value in query) { trace.Add(value.ToString()); } }
                    catch (InvalidOperationException) { trace.Add("threw"); }
                    return string.Join("|", trace);
                }
            }
            """;
        await Same(source, predicate);
    }

    [Fact]
    public async Task CustomNegationEqualityAndFloatingPointNaNAreNotInverted()
    {
        var first = TestSpan.Create("id => !new Flag() && new Flag() == new Flag() && new[] { 0 }.Any(p => p == id)");
        var second = TestSpan.Create("value => value < 0 && new[] { 0 }.Any(p => p == value)");
        var outcome = await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System;
                using System.Linq;
                using System.Collections.Generic;
                class C
                {
                    static List<string> trace = new();
                    readonly struct Flag
                    {
                        public static bool operator !(Flag value) { trace.Add("custom!"); return true; }
                        public static bool operator ==(Flag left, Flag right) { trace.Add("custom=="); return true; }
                        public static bool operator !=(Flag left, Flag right) { trace.Add("custom!="); return true; }
                        public override bool Equals(object? other) => false;
                        public override int GetHashCode() => 0;
                    }
                    public static string Run()
                    {
                        trace.Clear();
                        var first = new[] { 0 }.Any({{first}});
                        var second = new[] { double.NaN, 1.0 }.Any({{second}});
                        trace.Add(first + ":" + second);
                        return string.Join("|", trace);
                    }
                }
                """)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, first)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, second)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, first, CompoundPredicateCodeFixProvider.BlockKey)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, second, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(first)
            .ExpectCompiles()
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(second)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("custom!|custom==", outcome.OriginalOutput);
        Assert.DoesNotContain("custom!=", outcome.OriginalOutput);
    }

    [Fact]
    public async Task DepthOnlyRewriteRetainsEvaluationAndEmptySequenceOutcomes()
    {
        var predicate = TestSpan.Create("a => Source(size).All(b => Source(size).Any(c => c == a + b))");
        var source = $$"""
            using System;
            using System.Linq;
            using System.Collections.Generic;
            class C
            {
                static List<string> trace = new();
                static IEnumerable<int> Source(int count)
                {
                    try { trace.Add("start" + count); for (var index = 0; index < count; index++) { yield return index; } }
                    finally { trace.Add("dispose" + count); }
                }
                public static string Run()
                {
                    trace.Clear();
                    for (var size = 0; size < 3; size++)
                    {
                        var result = Source(size).Any({{predicate}});
                        trace.Add(result.ToString());
                    }
                    return string.Join("|", trace);
                }
            }
            """;
        await Same(source, predicate);
    }

    private static async Task Same(string source, TestSpan predicate)
    {
        await Fixes.CompoundPredicates()
            .WithSource(source)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, predicate, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(predicate)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
