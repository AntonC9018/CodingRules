using Microsoft.CodeAnalysis.CodeFixes;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class CompoundPredicateFixAllTests
{
    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task SequentialEditsIncludeNewDepthFindingsAndAreStable(FixAllScope scope)
    {
        var deep = TestSpan.Create("a => ids.Any(b => ids.Any(c => ids.Any(d => d == a)))");
        var compound = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");

        await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static bool M(int[] ids) => ids.Any({{deep}});
                    static bool N(int[] ids) => ids.Any({{compound}});
                }
                """)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, deep)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, compound)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).OnAll(scope)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task UnsafeEarlierFindingDoesNotBlockSafeLaterFinding()
    {
        var first = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");
        var last = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");

        var outcome = await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static bool First(int[] ids) => ids.Any({{first}});
                    static int Line([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => line;
                    static int Observed() => Line();
                    static bool Last(int[] ids) => ids.Any({{last}});
                }
                """)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, first)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, last)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, first)
            .ExpectNoFix(CompoundPredicateAnalyzer.Rule, first)
            .RunAsync();

        Assert.Contains("static bool First(int[] ids) => ids.Any(id => id > 0", outcome.Text);
        Assert.Contains("return true;", outcome.Text);
    }
}
