using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedComputationTests
{
    private const string Prelude = """
        using System;
        using System.IO;
        using System.Linq;
        using System.Collections.Generic;
        using System.Text.Json.Nodes;
        class C
        {
            record Result(int Exit, string[] Errors, bool ReportRemaining);
            class CliOutputStreamingException(string message, Exception inner) : Exception(message, inner);
            class CalendarStreamingException(Result result, Exception inner) : Exception("stream", inner);
            record Key(string Value);
            record NodeDataKey<T>(Key Key);
            class Node { public object GetOrAdd<T>(NodeDataKey<T> key) => key; }
            interface IKeyEqualityComparer<T> { }
            static Exception StreamingFailure(Exception inner) => inner;
            static string ResolvePath(string path) => Path.GetFullPath(path);
        """;

    private static readonly Regex MarkerSegment = new(@"(?<id>CR[0-9]{4}): (?<text>[^|]+)");

    public static TheoryData<string, string, string[]> Cases => new()
    {
        { "static Exception M(string[] outcomes, Exception inner) => new CalendarStreamingException(new Result(outcomes.Any(x => x == \"completed\") ? 6 : 1, [\"Output streaming failed.\"], false), inner);", "CR0301", [StatementOperationCodeFixProvider.ExpandKey] },
        { "static object M<T>(Node node, JsonObject action) => node.GetOrAdd(new NodeDataKey<T>(new(action[\"key\"]!.GetValue<string>().Split('.')[0])));", "CR0300", [StatementOperationCodeFixProvider.ExpandKey, StatementOperationCodeFixProvider.ExtractKey] },
        { "static string[] M(string? profile, string[] parts) { var path = profile is null ? new[] { \"defaults\" }.Concat(parts).ToArray() : new[] { \"profiles\", profile }.Concat(parts).ToArray(); return path; }", "CR0301", [StatementOperationCodeFixProvider.ExpandKey] },
        { "static bool M(IServiceProvider provider, Type value, int length) { if (length != 0 && provider.GetService(typeof(IKeyEqualityComparer<>).MakeGenericType(value.GetGenericArguments()[0])) is null) { return false; } return true; }", "CR0300", [StatementOperationCodeFixProvider.ExtractKey] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task PinnedNonMessageComputationsHaveSavedFixes(string member, string id, string[] keys)
    {
        var rule = id == "CR0301"
            ? StatementOperationAnalyzer.ConditionalRule
            : StatementOperationAnalyzer.NestedRule;
        var test = Fixes.StatementOperations()
            .WithSource(Prelude + member + "}")
            .ExpectCompiles()
            .ExpectDiagnostic(rule)
            .ExpectFixes(rule, null, keys);

        foreach (var key in keys)
        {
            await test
                .Fix(rule, key).OnEach()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
        }
    }

    [Theory]
    [InlineData("static void M(Exception ex) { throw StreamingFailure(new CliOutputStreamingException(\"Calendar output streaming failed.\", ex)); }")]
    [InlineData("static int M(bool flag) { var value = flag ? 1 : 2; return value; }")]
    [InlineData("static string[] M(string[] parts) => new[] { \"defaults\" }.Concat(parts).ToArray();")]
    [InlineData("static int M(string[] values) => values.Any(x => x.Length > 0) ? 6 : 1;")]
    [InlineData("static TimeSpan M() => TimeSpan.FromMinutes(90);")]
    [InlineData("static string M(string? selected) { var path = selected is { } cache ? ResolvePath(cache) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), \"ScheduleLib\", \"cache\"); return path; }")]
    [InlineData("static int M(Type value) => value.GetGenericArguments().Length + 1;")]
    [InlineData("static Type[] M(Type value) { var arguments = value.GetGenericArguments(); return arguments; }")]
    public async Task SimpleNamedValuesAndLinearPipelinesRemainAccepted(string member)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(Prelude + member + "}")
            .RunAsync();
    }

    [Fact]
    public async Task ReviewedServiceReceiverChainRemainsAccepted()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            interface ISlugProvider { Task<string> SlugMap(CancellationToken cancellationToken); }
            class Services { public T GetRequiredService<T>() => default!; }
            class Context { public Services Services { get; } = new(); public CancellationToken CancellationToken { get; } }
            class C
            {
                static async Task<string> M(Context c)
                {
                    var slugLookup = await c.Services.GetRequiredService<ISlugProvider>()
                        .SlugMap(cancellationToken: c.CancellationToken);
                    return slugLookup;
                }
            }
            """;

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task SharedPackagedFindingsHaveExactLocationsAndRuntimeSafeActions()
    {
        var raw = ConsumerFixture.Read("Computations", "Findings.cs");
        var lookup = TestSpan.Create("new NodeDataKey<T>(new(action[\"key\"]!.GetValue<string>().Split('.')[0]))");
        var test = Fixes.StatementOperations()
            .WithAdditionalAnalyzers(new InlineConditionAnalyzer())
            .WithAdditionalCodeFixes(new InlineConditionCodeFixProvider())
            .WithSource(raw.Mark(lookup))
            .ExpectDiagnostics(ReadMarkers(raw));

        await test
            .Fix(StatementOperationAnalyzer.ConditionalRule, StatementOperationCodeFixProvider.ExpandKey).OnEach()
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnEach()
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).OnSingle()
            .ExpectSameOutput()
            .ExpectNoDiagnostics()
            .RunAsync();

        await test
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExpandKey).On(lookup)
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task SharedPackagedAcceptedCasesRemainSilent()
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(new InlineConditionAnalyzer())
            .WithSource(ConsumerFixture.Read("Computations", "Accepted.cs"))
            .RunAsync();
    }

    [Theory]
    [InlineData("flag /* retain branch comment */")]
    [InlineData("span.IsEmpty")]
    public async Task CommentAndRefLikeBoundariesRetainTheirSource(string condition)
    {
        var source = "using System; using System.Linq; class C { static int[] M(bool flag, ReadOnlySpan<int> span, int[] parts) { var path = "
            + condition + " ? new[] { 1 }.Concat(parts).ToArray() : new[] { 2 }.Concat(parts).ToArray(); return path; } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Theory]
    [InlineData("// <auto-generated/>\n", null)]
    [InlineData("", "root = true\n[*.cs]\ndotnet_diagnostic.CR0301.severity = none\n")]
    [InlineData("#pragma warning disable CR0301\n", null)]
    public async Task NewConditionalCoverageHonorsGeneratedCodeAndConfiguration(string prefix, string? config)
    {
        var test = Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(prefix
                + "using System.Linq; class C { static int[] M(bool flag, int[] parts) => flag ? new[] { 1 }.Concat(parts).ToArray() : new[] { 2 }.Concat(parts).ToArray(); }");
        if (config is not null)
        {
            test = test.WithEditorConfig(config);
        }

        await test.RunAsync();
    }

    [Theory]
    [InlineData("class Provider { public object? GetService(System.Type type) => null; }")]
    [InlineData("namespace System { interface IServiceProvider { object? GetService(Type type); } } class Provider : System.IServiceProvider { public object? GetService(System.Type type) => null; }")]
    public async Task UncataloguedServiceMethodsRemainAccepted(string declarations)
    {
        await Analyzers.For<InlineConditionAnalyzer>(Projects.CSharp12)
            .WithSource(declarations
                + " class C { static bool M(Provider provider, System.Type type) { if (provider.GetService(type) is null) return false; return true; } }")
            .RunAsync();
    }

    [Fact]
    public async Task SourceImitationOfTypeMetadataRemainsAccepted()
    {
        const string source = """
            namespace System { class Type { public int[] GetGenericArguments() => []; } }
            class C
            {
                static int Use(int[] values) => values.Length;
                static int M(System.Type type) => Use(type.GetGenericArguments());
            }
            """;

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    private static IEnumerable<DiagnosticResult> ReadMarkers(string source)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var commentIndex = lines[index].IndexOf("// ", StringComparison.Ordinal);
            if (commentIndex < 0)
            {
                continue;
            }

            var code = lines[index][..commentIndex];
            foreach (Match match in MarkerSegment.Matches(lines[index][(commentIndex + 3)..]))
            {
                var text = match.Groups["text"].Value.Trim();
                var column = code.IndexOf(text, StringComparison.Ordinal);
                yield return new DiagnosticResult(match.Groups["id"].Value, DiagnosticSeverity.Warning)
                    .WithOptions(DiagnosticOptions.IgnoreAdditionalLocations)
                    .WithLocation(index + 1, column + 1);
            }
        }
    }
}
