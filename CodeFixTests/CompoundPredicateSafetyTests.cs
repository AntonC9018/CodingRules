using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class CompoundPredicateSafetyTests
{
    [Theory]
    [InlineData("static bool M(int[] ids) => ids.Any(id => id > 0 /* retained */ && ids.Any(p => p == id));")]
    [InlineData("static bool M(int[] ids) => ids.Any(id => id > 0 && ids.Any(p => p == id));\n"
        + "static int Later() => Line();")]
    [InlineData("static bool M(int[] ids) => ids.Any(id => Line() > 0 && ids.Any(p => p == id));")]
    [InlineData("static bool M(int[] ids) => Observe(ids.Any(id => id > 0 && ids.Any(p => p == id)));")]
    [InlineData("static bool M(int[] ids) => ids.Any(id => Observe(id > 0) && ids.Any(p => p == id));")]
    [InlineData("static System.Linq.Expressions.Expression<System.Func<int[], bool>> M() => "
        + "ids => ids.Any(id => id > 0 && ids.Any(p => p == id));")]
    [InlineData("static System.Linq.Expressions.Expression<System.Func<int[], bool>> M() => "
        + "ids => ids.Any(a => ids.Any(b => ids.Any(c => c == a)));")]
    public async Task ConfidentViolationsRemainReportedWhenFixIsUnsafe(string member)
    {
        await Fixes.CompoundPredicates()
            .WithSource("""
                using System.Linq;
                class C {
                    static int Line([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => line;
                    static bool Observe(bool condition,
                        [System.Runtime.CompilerServices.CallerArgumentExpression("condition")] string text = "") => condition;
                """ + member + "}")
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule)
            .ExpectNoFix(CompoundPredicateAnalyzer.Rule, span: null)
            .RunAsync();
    }

    [Fact]
    public async Task DownstreamIndexerCallerLineAlsoDeclinesFix()
    {
        var predicate = TestSpan.Create("id => id > 0 && ids.Any(p => p == id)");

        await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    public int this[int key, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0] => line;
                    static bool M(int[] ids) => ids.Any({{predicate}});
                    static int Later(C value) => value[0];
                }
                """)
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate)
            .ExpectNoFix(CompoundPredicateAnalyzer.Rule, predicate)
            .RunAsync();
    }

    [Fact]
    public async Task ExplicitCallerInformationAllowsSafeRewrite()
    {
        var predicate = TestSpan.Create("id => Line(17) > 0 && ids.Any(p => p == id)");

        await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    static int Line([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => line;
                    static bool M(int[] ids) => ids.Any({{predicate}});
                    static int Later() => Line(19);
                }
                """)
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate)
            .ExpectFixes(CompoundPredicateAnalyzer.Rule, predicate, CompoundPredicateCodeFixProvider.BlockKey)
            .Fix(CompoundPredicateAnalyzer.Rule, CompoundPredicateCodeFixProvider.BlockKey).On(predicate)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task UserDefinedLogicalOperatorsAreOutsideCompoundCatalogue()
    {
        await Analyzers.For<CompoundPredicateAnalyzer>(Projects.Preview)
            .WithSource("""
                using System.Linq;
                class C
                {
                    readonly struct Flag
                    {
                        public static bool operator true(Flag value) => true;
                        public static bool operator false(Flag value) => false;
                        public static Flag operator &(Flag left, Flag right) => left;
                        public static implicit operator bool(Flag value) => true;
                        public static implicit operator Flag(bool value) => new();
                    }
                    static bool M(int[] ids) => ids.Any(id => new Flag() && (Flag)ids.Any(p => p == id));
                    static bool Nullable(bool? flag, int[] ids) => ids.Any(id => (flag & ids.Any(p => p == id)) == true);
                }
                """)
            .ExpectCompiles()
            .RunAsync();
    }

    [Theory]
    [InlineData("dynamic")]
    [InlineData("Flag")]
    public async Task DepthOnlyFixDeclinesDifferentReturnAndConditionalTruthBindings(string type)
    {
        var predicate = TestSpan.Create("a => Wrap(ids.Any(b => ids.Any(c => c == a)))");

        await Fixes.CompoundPredicates()
            .WithSource($$"""
                using System.Linq;
                class C
                {
                    readonly struct Flag
                    {
                        public static bool operator true(Flag value) => false;
                        public static bool operator false(Flag value) => true;
                        public static implicit operator bool(Flag value) => true;
                    }
                    static {{type}} Wrap(bool value) => new Flag();
                    static bool M(int[] ids) => ids.Any({{predicate}});
                }
                """)
            .ExpectCompiles()
            .ExpectDiagnostic(CompoundPredicateAnalyzer.Rule, predicate)
            .ExpectNoFix(CompoundPredicateAnalyzer.Rule, predicate)
            .RunAsync();
    }
}
