using Microsoft.CodeAnalysis.CodeActions;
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

        var original = await Fixes.CompoundPredicates()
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
            .ExpectNoFix(CompoundPredicateAnalyzer.Rule, first)
            .RunAsync();

        var provider = new CompoundPredicateCodeFixProvider();
        var context = new FixAllContext(
            original.Document,
            provider,
            FixAllScope.Document,
            CompoundPredicateCodeFixProvider.BlockKey,
            provider.FixableDiagnosticIds,
            new KnownDiagnostics(original.Diagnostics),
            CancellationToken.None);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        Assert.NotNull(action);
        var operation = Assert.Single(
            (await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>());
        var fixedText = (await operation.ChangedSolution.GetDocument(original.Document.Id)!.GetTextAsync()).ToString();

        var remainingFirst = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");
        await Fixes.CompoundPredicates()
            .WithSource(fixedText.Mark(remainingFirst))
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, remainingFirst)
            .ExpectNoFix(CompoundPredicateAnalyzer.Rule, remainingFirst)
            .RunAsync();

        Assert.Contains("static bool First(int[] ids) => ids.Any(id => id > 0", fixedText);
        Assert.Contains("return true;", fixedText);
    }
}
