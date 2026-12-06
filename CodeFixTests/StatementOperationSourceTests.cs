using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class StatementOperationSourceTests
{
    [Fact]
    public async Task ImmutableArrayJoinPipelineAndDeferredFormattableReturnRemainAllowed()
    {
        const string source = """
            using System;
            using System.Collections.Immutable;
            using System.Collections.Generic;
            using System.Linq;
            class C
            {
                readonly record struct Category(string Name);
                readonly record struct Info(Category Category, ImmutableArray<string> Values);
                static FormattableString CategoryValue(Category category, string value) => $"{category.Name}:{value}";
                static string RenderList(Info list)
                {
                    var values = string.Join(", ", list.Values.Select(value => CategoryValue(list.Category, value)));
                    return values;
                }
                static FormattableString? RenderLinks(List<FormattableString> links)
                {
                    return links.Count == 0 ? null : (FormattableString)$"{string.Join(" · ", links)}";
                }
            }
            """;

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    public async Task BomOffsetsKeepDistinctReadsAndLengthOrdering(string key)
    {
        var first = TestSpan.Create("hasBom ? 3 : 0");
        var second = TestSpan.Create("bytes.Length - (hasBom ? 3 : 0)");
        var source = $$"""
            using System.Text;
            public class C
            {
                public static string Run()
                {
                    Encoding encoding = Encoding.UTF8;
                    byte[] bytes = { 239, 187, 191, 65 };
                    bool hasBom = true;
                    var text = encoding.GetString(bytes, {{first}}, {{second}});
                    return text;
                }
            }
            """;

        var test = Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.ConditionalRule, first)
            .ExpectDiagnostic(StatementOperationAnalyzer.ConditionalRule, second);

        var outcome = key == StatementOperationCodeFixProvider.ExtractKey
            ? await test
                .Fix(StatementOperationAnalyzer.ConditionalRule, key).On(first)
                .ExpectCompiles()
                .ExpectDiagnostic(StatementOperationAnalyzer.ConditionalRule, second)
                .ExpectOutput("A")
                .Fix(StatementOperationAnalyzer.ConditionalRule, key).On(second)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectOutput("A")
                .RunAsync()
            : await test
                .Fix(StatementOperationAnalyzer.ConditionalRule, key).On(first)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectOutput("A")
                .RunAsync();

        Assert.Equal(2, (await outcome.Document.GetSyntaxRootAsync())!.DescendantTokens().Count(token => token.ValueText == "hasBom") - 1);
    }

    [Theory]
    [InlineData(StatementOperationCodeFixProvider.ExtractKey)]
    [InlineData(StatementOperationCodeFixProvider.ExpandKey)]
    public async Task ReadonlyCsvFieldConstructionRemainsOneOccurrence(string key)
    {
        var nested = TestSpan.Create("new CsvField(currentField.ToString(0, currentField.Length), quotedFields.Count > 0)");
        var source = $$"""
            using System.Collections.Generic;
            using System.Text;
            public class C
            {
                readonly record struct CsvField(string Value, bool Quoted);
                public static string Run()
                {
                    var current = new List<CsvField>();
                    var currentField = new StringBuilder("field");
                    var quotedFields = new List<int> { 1 };
                    current.Add({{nested}});
                    currentField.Clear();
                    return current[0].Value;
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .Fix(StatementOperationAnalyzer.NestedRule, key).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectOutput("field")
            .RunAsync();
    }

    [Fact]
    public async Task ThirdCollectionElementRetainsTheOriginalPosition()
    {
        var nested = TestSpan.Create("""Path.Combine(AppContext.BaseDirectory.Trim(), "..", "..", "..", "wwwroot")""");
        var source = $$"""
            using System;
            using System.IO;
            using System.Collections.Generic;
            public class C
            {
                static List<string> events = new();
                static string First() { events.Add("first"); return "a"; }
                static string Second() { events.Add("second"); return "b"; }
                public static string Run()
                {
                    events.Clear();
                    string[] paths = [First(), Second(), Path.GetFullPath({{nested}})];
                    return string.Join(",", events) + ":" + paths.Length;
                }
            }
            """;

        await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, nested)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                nested,
                StatementOperationCodeFixProvider.ExtractKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(nested)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectOutput("first,second:3")
            .RunAsync();
    }
}
