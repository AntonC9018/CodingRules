using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

/// <summary>
/// Exact output of generated steps: TODO_ placeholders, no result variables or
/// aliases of unchanged values, and no blank lines added around generated code.
/// The pilot sources are the reviewed shapes that motivated each rule.
/// </summary>
public sealed class GeneratedStepShapeTests
{
    [Fact]
    public async Task ConditionExtractionIsACompactGuardClauseFunctionDefinedBeforeUse()
    {
        var condition = TestSpan.Create("a && b && c && d");
        const string expected = """
            public static class C
            {
                public static int M(bool a, bool b, bool c, bool d, int x)
                {
                    var y = x;

                    bool TODO_CONDITION()
                    {
                        if (!a)
                        {
                            return false;
                        }
                        if (!b)
                        {
                            return false;
                        }
                        if (!c)
                        {
                            return false;
                        }
                        if (!d)
                        {
                            return false;
                        }
                        return true;
                    }
                    if (TODO_CONDITION())
                    {
                        return y;
                    }
                    return 0;
                }
            }
            """;
        var outcome = await Fixes.InlineConditions()
            .WithSource($$"""
                public static class C
                {
                    public static int M(bool a, bool b, bool c, bool d, int x)
                    {
                        var y = x;

                        if ({{condition}})
                        {
                            return y;
                        }
                        return 0;
                    }
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.ExcessRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.ExcessRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.ExcessRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .RunAsync();

        Assert.Equal(expected, outcome.Text);
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey, """
                int TODO_CALCULATION()
                {
                    return Get(Get(x));
                }
                var y = Use(TODO_CALCULATION());
                return y;
        """)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey, """
                int TODO_VARIABLE = Get(Get(x));
                var y = Use(TODO_VARIABLE);
                return y;
        """)]
    public async Task ValueExtractionStagesOnlyTheNestedWork(string key, string body)
    {
        var operation = TestSpan.Create("Get(Get(x))");
        const string prefix = """
            public static class C
            {
                static int Get(int value) => value;
                static int Use(int value) => value;
                public static int M(int x)
                {

            """;
        const string suffix = "\n    }\n}";
        var outcome = await Fixes.StatementOperations()
            .WithSource(prefix + "        var y = Use(" + operation + ");\n        return y;" + suffix)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, operation)
            .Fix(StatementOperationAnalyzer.NestedRule, key).On(operation)
            .RunAsync();

        Assert.Equal(prefix + body + suffix, outcome.Text);
    }

    [Theory]
    [InlineData("b.Append(Get(Get(x))).Append(x);", "b.Append(TODO_VARIABLE).Append(x);")]
    [InlineData("var n = b.Append(Get(Get(x))).Length;", "var n = b.Append(TODO_VARIABLE).Length;")]
    public async Task ExpansionKeepsTheChainWhenLaterLinksStageNoWork(string statement, string kept)
    {
        var operation = TestSpan.Create("Get(Get(x))");
        const string prefix = """
            using System.Text;
            public static class C
            {
                static int Get(int value) => value;
                public static void M(StringBuilder b, int x)
                {

            """;
        const string suffix = "\n    }\n}";
        var outcome = await Fixes.StatementOperations()
            .WithSource((prefix + "        " + statement + suffix).Mark(operation))
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, operation)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(operation)
            .RunAsync();

        Assert.Equal(prefix + "        int TODO_VARIABLE = Get(Get(x));\n        " + kept + suffix, outcome.Text);
    }

    [Fact]
    public async Task AssignmentInAConditionIsHoistedIntoItsDeclaration()
    {
        var first = TestSpan.Create("(c = Nullable.Compare(x.Year, y.Year)) != 0");
        var second = TestSpan.Create("(c = string.Compare(x.Name, y.Name, StringComparison.Ordinal)) != 0");
        const string expected = """
            using System;
            public static class C
            {
                public sealed class S { public int? Year; public int? Grade; public string? Name; }
                public static int CompareScopes(S x, S y)
                {
                    int c = Nullable.Compare(x.Year, y.Year);
                    if (c != 0)
                    {
                        return c;
                    }
                    c = string.Compare(x.Name, y.Name, StringComparison.Ordinal);
                    if (c != 0)
                    {
                        return c;
                    }
                    return Nullable.Compare(x.Grade, y.Grade);
                }
            }
            """;
        var outcome = await Fixes.InlineConditions()
            .WithSource($$"""
                using System;
                public static class C
                {
                    public sealed class S { public int? Year; public int? Grade; public string? Name; }
                    public static int CompareScopes(S x, S y)
                    {
                        int c;
                        if ({{first}})
                        {
                            return c;
                        }
                        if ({{second}})
                        {
                            return c;
                        }
                        return Nullable.Compare(x.Grade, y.Grade);
                    }
                }
                """)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, first)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, second)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(first)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, second)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(second)
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Equal(expected, outcome.Text);
    }

    [Fact]
    public async Task DecisionValueExtractionLeavesNoBlankLine()
    {
        var found = TestSpan.Create("found");
        const string expected = """
            public static class C
            {
                public static bool M(bool a, bool b, int c)
                {
                    bool TODO_CONDITION()
                    {
                        if (!a)
                        {
                            return c > 0;
                        }
                        return b;
                    }
                    bool found = TODO_CONDITION();
                    return found;
                }
            }
            """;
        var outcome = await Fixes.For<DecisionValueAnalyzer, DecisionValueCodeFixProvider>(Projects.Preview)
            .WithSource($$"""
                public static class C
                {
                    public static bool M(bool a, bool b, int c)
                    {
                        bool {{found}};
                        if (a)
                        {
                            found = b;
                        }
                        else
                        {
                            found = c > 0;
                        }
                        return found;
                    }
                }
                """)
            .ExpectDiagnostic(DecisionValueAnalyzer.Rule, found)
            .Fix(DecisionValueAnalyzer.Rule).On(found)
            .RunAsync();

        Assert.Equal(expected, outcome.Text);
    }

    [Fact]
    public async Task LevenshteinInnerLoopKeepsIndexOffsetsInline()
    {
        var nested = TestSpan.Create("Math.Min(current[j - 1] + 1, previous[j] + 1)");
        var test = Fixes.StatementOperations()
            .WithAdditionalAnalyzers(RelatedAnalyzers.OfConditions())
            .WithSource($$"""
                using System;
                public static class C
                {
                    public static string Run() => Distance("kitten", "sitting").ToString();
                    static int Distance(string first, string second)
                    {
                        var previous = new int[second.Length + 1];
                        var current = new int[second.Length + 1];
                        for (var j = 0; j <= second.Length; j++) previous[j] = j;
                        for (var i = 1; i <= first.Length; i++)
                        {
                            current[0] = i;
                            for (var j = 1; j <= second.Length; j++)
                            {
                                var cost = first[i - 1] == second[j - 1] ? 0 : 1;
                                current[j] = Math.Min({{nested}}, previous[j - 1] + cost);
                            }
                            (previous, current) = (current, previous);
                        }
                        return previous[second.Length];
                    }
                }
                """)
            .ExpectCompiles()
            // The nested Min and its offsets form one finding; a[j - 1] alone is no calculation.
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .ExpectOutput("3");

        foreach (var key in new[] { StatementOperationCodeFixProvider.ExtractKey, StatementOperationCodeFixProvider.ExpandKey })
        {
            var outcome = await test
                .Fix(StatementOperationAnalyzer.NestedRule, key).On(nested)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();

            Assert.DoesNotContain("= j - 1;", outcome.Text);
        }
    }

    [Theory]
    [InlineData("sb.Append('\\'').Append(lesson.Name).Append('\\'').Append(\" slot \").Append(lesson.Index).Append(\", subgroup: \").Append(sub ?? \"all\");")]
    [InlineData("Assert(Directory.GetFiles(path));")]
    [InlineData("notices.Add(new(\"omitted\", $\"Expelled registry student: {registryName}\"));")]
    [InlineData("var bytes = Encoding.UTF8.GetBytes(text);")]
    [InlineData("var copy = registryName;")]
    [InlineData("var values = notices.Where(notice => notice.Kind == \"omitted\").Select(notice => notice.Detail).ToList();")]
    public async Task ReviewedPilotShapesAreAccepted(string statement)
    {
        var source = """
            using System.Collections.Generic;
            using System.IO;
            using System.Linq;
            using System.Text;
            public static class C
            {
                public sealed record Notice(string Kind, string Detail);
                public sealed class Lesson { public string Name = ""; public int Index; }
                static void Assert(System.Collections.IEnumerable items) { }
                public static void M(StringBuilder sb, Lesson lesson, string? sub, string path, List<Notice> notices, string registryName, string text)
                {
                    STATEMENT
                }
            }
            """.Replace("STATEMENT", statement);
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers([new InlineConditionAnalyzer(), .. RelatedAnalyzers.OfConditions()])
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("!parser.IsEmpty || name is null")]
    [InlineData("parser.IsEmpty && name is not null && name.Length > 0")]
    public async Task ShortSimpleGuardsAreAccepted(string condition)
    {
        var source = """
            public static class C
            {
                public sealed class Parser { public bool IsEmpty => true; }
                public static bool M(Parser parser, string? name)
                {
                    if (CONDITION)
                    {
                        return false;
                    }
                    return true;
                }
            }
            """.Replace("CONDITION", condition);
        await Analyzers.For<InlineConditionAnalyzer>(Projects.CSharp12)
            .WithSource(source)
            .RunAsync();
    }
}
