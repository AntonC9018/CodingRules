using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class InlineConditionDogfoodTests
{
    public static IEnumerable<object[]> ReferenceCases()
    {
        // Repeated StartsWith chain in an if-condition (CR0204).
        yield return
        [
            """
            class C
            {
                void M(string lowered)
                {
                    if (lowered.StartsWith("sent", System.StringComparison.Ordinal)
                        || lowered.StartsWith("applied", System.StringComparison.Ordinal)
                        || lowered.StartsWith("https://", System.StringComparison.Ordinal)
                        || lowered.StartsWith("mail seems broken", System.StringComparison.Ordinal))
                    {
                    }
                }
            }
            """,
            "CR0204",
            false,
        ];

        // Multi-byte UTF-8 BOM check assigned to a local (CR0201).
        yield return
        [
            """
            class C
            {
                void M(byte[] bytes)
                {
                    var hasBom = bytes.Length >= 3
                        && bytes[0] == 0xEF
                        && bytes[1] == 0xBB
                        && bytes[2] == 0xBF;
                }
            }
            """,
            "CR0201",
            false,
        ];

        // Null guard combined with transforming string.Equals calls (CR0203).
        yield return
        [
            """
            class C
            {
                void M(string? rowPath, string key)
                {
                    if (rowPath is not null
                        && string.Equals(
                            rowPath.Replace('\\', '/'),
                            key.Replace('\\', '/'),
                            System.StringComparison.OrdinalIgnoreCase))
                    {
                        System.Console.WriteLine(true);
                    }
                }
            }
            """,
            "CR0203",
            false,
        ];

        // CSV quoting predicate with 5 clauses (CR0201).
        yield return
        [
            """
            class C
            {
                void M(bool wasQuoted, string value)
                {
                    var needsQuotes = wasQuoted
                        || value.Contains(',')
                        || value.Contains('"')
                        || value.Contains('\r')
                        || value.Contains('\n');
                }
            }
            """,
            "CR0201",
            false,
        ];

        // TryGetProperty out-variable used inside the branch (flow-preserving CR0203).
        yield return
        [
            """
            class C
            {
                void M(System.Text.Json.JsonElement root)
                {
                    if (root.TryGetProperty("field", out var value)
                        && value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        System.Console.WriteLine(value);
                    }
                }
            }
            """,
            "CR0203",
            true,
        ];

        // Static lambda filtering build artifacts via repeated EndsWith calls (CR0204).
        yield return
        [
            """
            class C
            {
                void M()
                {
                    System.Func<string, bool> filter = static name =>
                        !name.EndsWith(".aux", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".log", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".out", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".fls", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".fdb_latexmk", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".xdv", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".synctex.gz", System.StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".bak", System.StringComparison.OrdinalIgnoreCase);
                }
            }
            """,
            "CR0204",
            false,
        ];
    }

    [Theory]
    [MemberData(nameof(ReferenceCases))]
    public async Task ReferenceShapeDiagnosesAndFixes(string source, string id, bool flowPreserving)
    {
        // Outside a whole return, a flow-preserving if is expanded and the rest is extracted.
        var key = flowPreserving ? InlineConditionCodeFixProvider.ExpandKey : InlineConditionCodeFixProvider.ExtractKey;
        string[] expectedFixes = flowPreserving
            ? [InlineConditionCodeFixProvider.ExpandKey]
            : source.Contains("=>", StringComparison.Ordinal)
                ? [InlineConditionCodeFixProvider.ExtractKey, InlineConditionCodeFixProvider.ExpandKey]
                : [InlineConditionCodeFixProvider.ExtractKey];

        await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectDiagnostic(id)
            .ExpectFixes(id, span: null, expectedFixes)
            .Fix(id, key).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("class C { bool M(int index, string[] fields) => index < 0 || index >= fields.Length; }")]
    [InlineData("class C { enum Mode { Flowing } class P { public Mode LayoutMode; public object? PageLayout; } void M(P p) { if (p.LayoutMode == Mode.Flowing && p.PageLayout is not null) { } } }")]
    [InlineData("class C { bool M(double value) => !double.IsFinite(value) || value <= 0; }")]
    [InlineData("class C { bool M(string? path) => path is null || !System.IO.Directory.Exists(path); }")]
    [InlineData("class C { bool M(string status) => status.StartsWith(\"a\", System.StringComparison.Ordinal) || status.StartsWith(\"b\", System.StringComparison.Ordinal); }")]
    public async Task ReferenceBoundariesStayAllowed(string source)
    {
        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("System.Collections.Generic.Dictionary<string, int>")]
    [InlineData("System.Collections.Generic.IDictionary<string, int>")]
    [InlineData("System.Collections.Generic.IReadOnlyDictionary<string, int>")]
    public async Task DictionaryCatalogueMatchesEachSupportedDeclaration(string type)
    {
        var condition = TestSpan.Create("dict.TryGetValue(\"key\", out var value) && value > 0");
        await Fixes.InlineConditions()
            .WithSource("class C { void M(" + type + " dict) { if (" + condition + ") System.Console.WriteLine(value); } }")
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectFixes(InlineConditionAnalyzer.OperationsRule, condition, InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("text.Trim().StartsWith(\"a\")")]
    [InlineData("System.Convert.ToInt32(text) > 0")]
    [InlineData("System.Guid.Parse(text) != System.Guid.Empty")]
    [InlineData("(int)value > 0")]
    public async Task ProducingCatalogueLeavesTerminateAfterEitherFix(string expression)
    {
        var condition = TestSpan.Create(expression);
        var test = Fixes.InlineConditions()
            .WithSource("class C { bool M(string text, double value) => " + condition + "; }")
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey,
                InlineConditionCodeFixProvider.ExpandKey);

        await ExpectClean(test.Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).On(condition));
        await ExpectClean(test.Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(condition));
    }

    private static async Task ExpectClean(CodeFixChain<DefaultVerifier> chain)
    {
        await chain.ExpectCompiles().ExpectNoDiagnostics().RunAsync();
    }
}
