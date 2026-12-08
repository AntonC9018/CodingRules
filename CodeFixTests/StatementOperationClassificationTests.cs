using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class StatementOperationClassificationTests
{
    private const string Prelude = "using System; using System.Linq; class C { static int Use(int value) => value; static string Use(string value) => value; static int Get(int value = 1) => value; static int Collect(params int[] values) => 1; static T Identity<T>(T value) => value; ";

    [Theory]
    [InlineData("string.Join(\",\", values.Select(x => x))", "Enumerable", "")]
    [InlineData("string.Join(\",\", values.AsQueryable().Select(x => x))", "Queryable", "")]
    [InlineData("string.Join(\",\", System.Linq.Enumerable.Select(values, x => x))", "Enumerable", "")]
    [InlineData("string.Join(\",\", System.Linq.Enumerable.Select(System.Array.ConvertAll(values, x => x + 1), x => x))", "Enumerable", "namespace System.Linq { static class Enumerable { public static System.Collections.Generic.IEnumerable<int> Select(int[] values, System.Func<int, int> selector) => values; } }")]
    [InlineData("string.Join(\",\", System.Linq.Queryable.Select(System.Array.ConvertAll(values, x => x + 1), x => x))", "Queryable", "namespace System.Linq { static class Queryable { public static System.Collections.Generic.IEnumerable<int> Select(int[] values, System.Func<int, int> selector) => values; } }")]
    public async Task NetstandardFrameworkPipelinesAreAllowedButSourceImitationsStillWarn(string expression, string type, string imitation)
    {
        var source = "using System.Linq; class C { static string M(int[] values) => " + expression + "; } " + imitation;
        var reference = MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, "References", "netstandard.dll"));
        var project = RoslynTestProject.Referencing(reference);
        var test = Analyzers.For<StatementOperationAnalyzer>(project)
            .WithSource(source);

        if (imitation.Length > 0)
        {
            test = test.ExpectDiagnostic(StatementOperationAnalyzer.NestedRule);
        }

        var outcome = await test.RunAsync();
        var model = (await outcome.Document.GetSemanticModelAsync())!;
        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        var select = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(call => call.Expression.ToString().EndsWith("Select", StringComparison.Ordinal));
        var symbol = Assert.IsAssignableFrom<IMethodSymbol>(model.GetSymbolInfo(select).Symbol);
        Assert.Equal(type, symbol.ContainingType.Name);
        Assert.Equal(imitation.Length == 0 ? "netstandard" : outcome.Document.Project.AssemblyName, symbol.ContainingAssembly.Name);
    }

    [Theory]
    [InlineData("const int Value = 1 + 2 + 3;", "return Value;")]
    [InlineData("", "const int constant = (1 + 2) + 3; return constant;")]
    [InlineData("", "switch (value) { case (1 + 2) + 3: return 1; default: return 0; }")]
    [InlineData("", "return value switch { 1 + 2 + 3 => 1, _ => 0 };")]
    [InlineData("", "return value is (1 + 2 + 3) ? 1 : 0;")]
    [InlineData("", "return value is not (1 + 2 + 3) ? 1 : 0;")]
    [InlineData("", "return value is >= (1 + 2 + 3) and < (4 + 5 + 6) ? 1 : 0;")]
    public async Task ConstantAndRuntimeArithmeticAreAcceptedWithMutationNeighborsStillFixable(string member, string body)
    {
        var mutation = TestSpan.Create("x++ + 1");
        var source = $$"""
            class C
            {
                {{member}}
                static int Constant(int value) { {{body}} }
                static int Runtime() { var value = 1 + 2 + 3; return value; }
                static int Mutation(int x) { return {{mutation}}; }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule, mutation)
            .ExpectFixes(
                StatementOperationAnalyzer.CombinedRule,
                mutation,
                StatementOperationCodeFixProvider.ExpandKey)
            .Fix(StatementOperationAnalyzer.CombinedRule, StatementOperationCodeFixProvider.ExpandKey).On(mutation)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task RuntimePatternGuardRemainsFixable()
    {
        var nested = TestSpan.Create("Get(Get(x))");
        var source = $$"""
            {{Prelude}}
                static int M(object value) => value switch { int x when Use({{nested}}) > 0 => x, _ => 0 };
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("Use(Get())")]
    [InlineData("Use(Get() + 1)")]
    [InlineData("Use(Collect())")]
    [InlineData("Use(1 + 2)")]
    [InlineData("Use(1 + 2 + 3)")]
    [InlineData("Use($\"value:{a + 1}\")")]
    [InlineData("Use(-1)")]
    [InlineData("Use(nameof(Get))")]
    [InlineData("Use(text.Trim())")]
    [InlineData("Use(text.ToString())")]
    [InlineData("Use(text.Length)")]
    [InlineData("Use(values[a + 1])")]
    [InlineData("Use(values[a - 1] + values[a + 1])")]
    [InlineData("Use(Collect(a))")]
    [InlineData("Use(Identity<int>(a))")]
    [InlineData("Use(int.Parse(text))")]
    [InlineData("Use($\"value:{a}:{text.Length}\")")]
    [InlineData("Use(text.Replace(\"a\", \"b\").Trim())")]
    [InlineData("Use(string.Join(\",\", values.Select(x => x + 1).Where(x => x > a)))")]
    [InlineData("string.Join(\",\", values.Select(x => Get(x)))")]
    public async Task DirectAndSimpleValuesRemainAllowed(string expression)
    {
        var source = Prelude + "static void M(string text, int a, int[] values) { " + expression + "; } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("Use(Get(Get(value: a)))", "CR0300", StatementOperationCodeFixProvider.ExpandKey, StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData("Use(Collect(Array.Empty<int>()))", "CR0300", StatementOperationCodeFixProvider.ExpandKey, StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData("Use(flag ? a : b)", "CR0301", StatementOperationCodeFixProvider.ExtractKey, StatementOperationCodeFixProvider.ExpandKey)]
    [InlineData("Use(a++)", "CR0300", StatementOperationCodeFixProvider.ExpandKey)]
    [InlineData("Use((a = b))", "CR0300", StatementOperationCodeFixProvider.ExpandKey)]
    public async Task SourceArgumentBoundaryIsMechanical(string expression, string id, params string[] keys)
    {
        var source = Prelude + "static void M(int a, int b, double number, bool flag) { " + expression + "; } }";
        var test = Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(id)
            .ExpectFixes(id, span: null, keys);

        foreach (var key in keys)
        {
            await test
                .Fix(id, key).OnSingle()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
        }
    }

    [Theory]
    [InlineData("var value = flag ? a : b;")]
    [InlineData("a = flag ? a : b;")]
    [InlineData("return flag ? a : b;")]
    public async Task WholeNamedOrDirectReturnedConditionalIsAllowed(string statement)
    {
        var suffix = statement.StartsWith("return", StringComparison.Ordinal) ? "" : "return a;";
        var source = "class C { static int M(bool flag, int a, int b) { " + statement + suffix + " } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData(nameof(StatementOperationAnalyzer.ConditionalRule), nameof(StatementOperationAnalyzer.NestedRule))]
    [InlineData(nameof(StatementOperationAnalyzer.NestedRule), nameof(StatementOperationAnalyzer.ConditionalRule))]
    public async Task DisabledHigherReasonExposesEnabledReason(string disabledRule, string expectedRule)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSeverity(Rule(disabledRule), ReportDiagnostic.Suppress)
            .WithSource(Prelude + "static int M(bool flag) => Use(flag ? 1 : 2); }")
            .ExpectDiagnostic(Rule(expectedRule))
            .RunAsync();
    }

    [Theory]
    [InlineData("#pragma warning disable CR0302\n", "#pragma warning restore CR0302\n")]
    [InlineData("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Readability\", \"CR0302\", Justification = \"Formula\")]\n", "")]
    public async Task StandardDriverSuppressionIsScopedToConsumedMutation(string before, string after)
    {
        var baselineFormula = TestSpan.Create("a++ + b + c");
        var baselineNeighbor = TestSpan.Create("a++ + b + c");
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    static int Formula(int a, int b, int c) => {{baselineFormula}};
                    static int Neighbor(int a, int b, int c) => {{baselineNeighbor}};
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule, baselineFormula)
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule, baselineNeighbor)
            .RunAsync();

        var suppressed = TestSpan.Create("a++ + b + c");
        var active = TestSpan.Create("a++ + b + c");
        var outcome = await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                {{before}}static int Formula(int a, int b, int c) => {{suppressed}};
                {{after}}static int Neighbor(int a, int b, int c) => {{active}};
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule, active)
            .RunAsync();

        var compilation = await outcome.Document.Project.GetCompilationAsync();
        var options = new CompilationWithAnalyzersOptions(
            outcome.Document.Project.AnalyzerOptions,
            null,
            true,
            false,
            reportSuppressedDiagnostics: true);
        var all = await compilation!
            .WithAnalyzers([new StatementOperationAnalyzer()], options)
            .GetAnalyzerDiagnosticsAsync();
        Assert.Equal(2, all.Length);
        Assert.Single(all.Where(item => item.IsSuppressed));
        Assert.Single(all.Where(item => !item.IsSuppressed));
    }

    private static DiagnosticDescriptor Rule(string name) => name switch
    {
        nameof(StatementOperationAnalyzer.ConditionalRule) => StatementOperationAnalyzer.ConditionalRule,
        nameof(StatementOperationAnalyzer.NestedRule) => StatementOperationAnalyzer.NestedRule,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}
