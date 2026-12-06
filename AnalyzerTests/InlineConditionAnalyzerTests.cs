using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionAnalyzerTests
{
    [Theory]
    [InlineData("values.Any(x =>\n{\n    return x > 0;\n}) || values.Skip(1).Any(x => x < 0)", true)]
    [InlineData("values.Any(x => x > 0\n    && x < 10)", true)]
    [InlineData("values.Any(x => x > 0)\n    || values.Skip(1).Any(x => x < 0)", false)]
    [InlineData("values.Any(x => x.ToString() == \"\"\"\n123\n\"\"\")", false)]
    [InlineData("values.Any(IsPositive)", false)]
    [InlineData("query.Any(x => x > 0\n    && x < 10)", false)]
    [InlineData("query.Any(x => x > 0\n    && x < 10) || values.Any(x => x < 0\n    && x > -10)", true)]
    public async Task DistinguishesMultilineDelegatesFromAcceptedIfConditions(string expression, bool reported)
    {
        const string prefix = "using System.Linq; class C { static bool IsPositive(int x) => x > 0; void M(int[] values, IQueryable<int> query) { if (";
        const string suffix = ") { } } }";
        var condition = TestSpan.Create(expression);
        var test = Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(prefix + (reported ? condition.ToString() : expression) + suffix);

        if (reported)
        {
            test = test.ExpectDiagnostic(InlineConditionAnalyzer.MultilineLambdaRule, condition);
        }

        await test.RunAsync();
    }

    [Theory]
    [InlineData("(a > 0 && b > 0) || (ready && text.Length > 0)", "CR0200")]
    [InlineData("a > 0 && b > 0 && ready && text.Length > 0", "CR0201")]
    [InlineData("a > 0 || text.EndsWith(\"x\")", "CR0202")]
    [InlineData("int.Parse(text) > 0", "CR0203")]
    [InlineData("text.StartsWith(\"a\") || text.StartsWith(\"b\") || text.StartsWith(\"c\")", "CR0204")]
    public async Task MarksWholeHostRoot(string expression, string id)
    {
        var condition = TestSpan.Create(expression);

        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource($"class C {{ void M(int a, int b, bool ready, string text) {{ if ({condition}) {{ }} }} }}")
            .ExpectDiagnostic(id, condition)
            .RunAsync();
    }

    [Fact]
    public async Task NestedFunctionOwnsItsConditionIndependently()
    {
        var lambda = TestSpan.Create("a && b && c && d");
        var local = TestSpan.Create("a && b && c && d");

        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource($"class C {{ void M(bool a, bool b, bool c, bool d) {{ System.Func<bool> f = () => {lambda}; bool Local() {{ return {local}; }} }} }}")
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, lambda)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, local)
            .RunAsync();
    }

    [Theory]
    [InlineData("!enabled || !parser.IsEmpty")]
    [InlineData("!parser.IsEmpty || name is null")]
    [InlineData("name is not null && other is null")]
    [InlineData("exit == 0 && name == \"profiles\" && data is System.Collections.Generic.IReadOnlyList<string> profiles")]
    [InlineData("count > 0 && count - 1 < limit && enabled")]
    public async Task SimpleGuardsOfUpToThreeOperandsAreAccepted(string expression)
    {
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource("class P { public bool IsEmpty; } class C { void M(bool enabled, P parser, string? name, string? other, int exit, object data, int count, int limit) { if ("
                + expression + ") { } } }")
            .RunAsync();
    }

    [Theory]
    [InlineData("a && b && c && d", "CR0201")]
    [InlineData("a && b && Read()", "CR0201")]
    [InlineData("a && b && int.Parse(\"1\") > 0", "CR0203")]
    [InlineData("a && (count = 1) > 0", "CR0203")]
    public async Task FourOperandsOrNonSimpleOperandsAreReported(string expression, string id)
    {
        var condition = TestSpan.Create(expression);

        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource("class C { static bool Read() => System.Console.ReadLine() is null; bool M(bool a, bool b, bool c, bool d, int count) { return "
                + condition + "; } }")
            .ExpectDiagnostic(id, condition)
            .RunAsync();
    }

    [Fact]
    public async Task UserLogicalOperatorsAreExcluded()
    {
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource("class C { public static C operator &(C a, C b) => a; public static C operator |(C a, C b) => a; public static bool operator true(C a) => true; public static bool operator false(C a) => false; void M(C a, C b, C c, C d) { if (a && b && c && d) { } } }")
            .RunAsync();
    }
}
