using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed partial class StringConcatenationTests
{
    [Theory]
    [InlineData("global::C.Value", "(global::C.Value)")]
    [InlineData("global::C.Get()", "(global::C.Get())")]
    [InlineData("Alias::C.Value", "(Alias::C.Value)")]
    [InlineData("(global::C.Value)", "(global::C.Value)")]
    [InlineData("Identity(global::C.Value)", "Identity(global::C.Value)")]
    [InlineData("value", "value")]
    public async Task AliasQualifiedHolesReparseWithoutRedundantParentheses(string operand, string hole)
    {
        var span = TestSpan.Create($"{operand} + \"!\"");
        var source = """
            using Alias = N;
            namespace N { public class C { public static string Value = "value"; } }
            public class C
            {
                public static string Value = "value";
                public static string Get() => Value;
                static string Identity(string value) => value;
                public static string Run() { string value = "value"; return OPERAND + "!"; }
            }
            """.Replace("OPERAND", operand).Mark(span);

        var outcome = await StringConcatenations()
            .WithSource(source)
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span)
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("{" + hole + "}", outcome.Text);
    }

    [Fact]
    public async Task BundledRoslynatorConcatRuleDoesNotCoverA10Addition()
    {
        var candidates = typeof(Roslynator.CSharp.Analysis.UseBlockBodyOrExpressionBodyAnalyzer).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type))
            .Select(type => (DiagnosticAnalyzer)Activator.CreateInstance(type)!)
            .Where(analyzer => analyzer.SupportedDiagnostics.Any(rule => rule.Id == "RCS1267"))
            .ToArray();
        Assert.NotEmpty(candidates);

        var span = TestSpan.Create("string.Concat(file, \".lock\")");
        await Analyzers.For<StringConcatenationAnalyzer>(Projects.Preview)
            .WithSource($$"""
                using System.Globalization;
                class C
                {
                    string Identifier(int index) => "desired-" + index.ToString(CultureInfo.InvariantCulture);
                    string Lock(string file) => file + ".lock";
                    string Alternative(string file) => {{span}};
                }
                """)
            .WithEditorConfig("root = true\n[*.cs]\ndotnet_analyzer_diagnostic.severity = none\ndotnet_diagnostic.RCS1267.severity = warning\n")
            .WithAdditionalAnalyzers(candidates)
            .ExpectDiagnostic("RCS1267", span)
            .RunAsync();
    }

    [Fact]
    public async Task SharedA10FixturePreservesInvariantIdentifiersNullPathsAndBindings()
    {
        const string expected = "desired--123|.lock|calendar.lock|~123";
        var test = StringConcatenations()
            .WithSource(Read("StringConcatenation", "Consumer.cs"))
            .WithEditorConfig(Read("StringConcatenation", ".editorconfig"))
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, severity: DiagnosticSeverity.Warning)
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, severity: DiagnosticSeverity.Warning)
            .ExpectOutput(expected);

        var original = await test.RunAsync();
        Assert.Contains(
            "\"desired-\" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)",
            original.Diagnostics[0].Location.SourceTree!.GetText().ToString(original.Diagnostics[0].Location.SourceSpan));
        Assert.Equal(
            "file + \".lock\"",
            original.Diagnostics[1].Location.SourceTree!.GetText().ToString(original.Diagnostics[1].Location.SourceSpan));

        var fixedOutcome = await test
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Equal(Read("Expected", "StringConcatenation.Fixed.cs.txt"), fixedOutcome.Text);
        Assert.Equal(await Bindings(original.Document), await Bindings(fixedOutcome.Document));
    }

    [Theory]
    [InlineData("error", false, 2)]
    [InlineData("none", false, 0)]
    [InlineData("warning", true, 0)]
    public async Task HonorsSeverityAndGeneratedCode(string severity, bool generated, int expected)
    {
        var source = Read("StringConcatenation", "Consumer.cs");
        if (generated)
        {
            source = "// <auto-generated/>\n#nullable enable\n" + source;
        }

        var config = Read("StringConcatenation", ".editorconfig")
            .Replace("CR1100.severity = warning", "CR1100.severity = " + severity);

        var test = StringConcatenations()
            .WithSource(source)
            .WithEditorConfig(config)
            .ExpectCompiles();

        test = expected == 0
            ? test.ExpectNoDiagnostics()
            : test
                .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, severity: DiagnosticSeverity.Error)
                .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, severity: DiagnosticSeverity.Error);

        await test.RunAsync();
    }

    [Theory]
    [InlineData("a + b", "string a, string b", true)]
    [InlineData("a + b", "int a, int b", false)]
    [InlineData("a + b", "dynamic a, string b", false)]
    [InlineData("a + b", "object a, string b", false)]
    [InlineData("a + b", "char a, string b", false)]
    [InlineData("a + (1 + 2)", "string a", false)]
    [InlineData("\"a\" + \"b\"", "", false)]
    [InlineData("a + null", "string a", false)]
    [InlineData("a /* keep */ + b", "string a, string b", false)]
    public async Task LimitsFindingsToRuntimeStringOperands(string expression, string parameters, bool reported)
    {
        var source = $"class C {{ object M({parameters}) => {expression}; }}";
        if (!reported)
        {
            await StringConcatenations()
                .WithSource(source)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
            return;
        }

        var span = TestSpan.Create(expression);
        await StringConcatenations()
            .WithSource(source.Mark(span))
            .ExpectCompiles()
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span)
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task LeavesImplicitUserConversionAndPragmaSuppression()
    {
        var span = TestSpan.Create("file + \".lock\"");
        await StringConcatenations()
            .WithSource($$"""
                readonly struct Text { public static implicit operator string(Text value) => "converted"; }
                class C
                {
                    string Converted(Text value) => value + ".lock";
                #pragma warning disable CR1100
                    string Suppressed(string file) => file + ".lock";
                #pragma warning restore CR1100
                    string Neighbor(string file) => {{span}};
                }
                """)
            .ExpectCompiles()
            .ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span)
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("Use(file + \".lock\")")]
    [InlineData("new Observer(file + \".lock\")")]
    [InlineData("observer[file + \".lock\"]")]
    public async Task LeavesCallerArgumentExpressionObservers(string expression)
    {
        var source = """
            using System.Runtime.CompilerServices;
            class Observer
            {
                public Observer(string value = "", [CallerArgumentExpression("value")] string? source = null) { }
                public string this[string value, [CallerArgumentExpression("value")] string? source = null] => source!;
            }
            class C
            {
                object M(string file, Observer observer) => EXPRESSION;
                static string Use(string value, [CallerArgumentExpression("value")] string? source = null) => source!;
            }
            """.Replace("EXPRESSION", expression);

        await StringConcatenations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task LeavesLaterLineObserversAndCollectionInitializers()
    {
        await StringConcatenations()
            .WithSource("""
                using System.Collections.Generic;
                using System.Runtime.CompilerServices;
                class Values : List<string> { public new void Add(string value) => base.Add(value); }
                class C
                {
                    Values M(string value) => new Values { value + ".lock" };
                    string N(string value) => value +
                        ".lock";
                    int Line() => Observe();
                    static int Observe([CallerLineNumber] int line = 0) => line;
                }
                """)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task LeavesInvalidSyntaxAndPreInterpolationLanguage()
    {
        await StringConcatenations()
            .WithSource("class C { string M(string file) => file + ; }")
            .AllowCompilerErrors()
            .ExpectNoDiagnostics()
            .RunAsync();

        await StringConcatenations()
            .InProject(Projects.Preview
                .WithLanguageVersion(LanguageVersion.CSharp5)
                .WithNullable(NullableContextOptions.Disable))
            .WithSource("class C { string M(string file) { return file + \".lock\"; } }")
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("Holder A(string file) => new Holder { [file + \".lock\"] = \"value\" };")]
    [InlineData("string B(string file) => file +\n \".lock\"; Values Later() => new Values { \"observed\" };")]
    public async Task LeavesImplicitIndexerAndLaterCollectionCallerObservers(string members)
    {
        var source = """
            using System;
            using System.Collections;
            using System.Runtime.CompilerServices;
            class Values : IEnumerable
            {
                public void Add(string value, [CallerLineNumber] int line = 0) { }
                public IEnumerator GetEnumerator() => Array.Empty<string>().GetEnumerator();
            }
            class Holder
            {
                public string this[string key, [CallerArgumentExpression("key")] string? source = null] { get => source!; set { } }
            }
            class C
            {
                MEMBERS
            }
            """.Replace("MEMBERS", members);

        await StringConcatenations()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task FixAllHandlesOverlappingTreesAndMultipleDocuments(FixAllScope scope)
    {
        var mainInner = TestSpan.Create("x + \"b\"");
        var mainOuter = TestSpan.Create($"x + (\"a\" + x) + Identity({mainInner})");
        var sameProject = TestSpan.Create("x + \"c\"");
        var otherInner = TestSpan.Create("x + \"b\"");
        var otherOuter = TestSpan.Create($"x + (\"a\" + x) + Identity({otherInner})");

        TestSpan[] remaining = scope switch
        {
            FixAllScope.Document => [sameProject, otherOuter, otherInner],
            FixAllScope.Project => [otherOuter, otherInner],
            _ => [],
        };

        var fixedAll = StringConcatenations()
            .WithSource($$"""partial class C { string A(string x) => {{mainOuter}}; static string Identity(string x) => x; }""")
            .WithAdditionalSource("Other.cs", $$"""partial class C { string B(string x) => {{sameProject}}; }""")
            .WithAdditionalProject("Third.cs", $$"""partial class D { string A(string x) => {{otherOuter}}; static string Identity(string x) => x; }""")
            .Fix(StringConcatenationAnalyzer.Rule).OnAll(scope)
            .ExpectCompiles();

        if (remaining.Length == 0)
        {
            fixedAll = fixedAll.ExpectNoDiagnostics();
        }
        else
        {
            fixedAll = remaining.Aggregate(
                fixedAll,
                (chain, span) => chain.ExpectDiagnostic(StringConcatenationAnalyzer.Rule, span));
        }

        await fixedAll.RunAsync();
    }

    private static string Read(string directory, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, directory, name));

    private static async Task<string[]> Bindings(Document document)
    {
        var root = await document.GetSyntaxRootAsync();
        var model = await document.GetSemanticModelAsync();
        return root!.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => model!.GetSymbolInfo(call).Symbol?.ToDisplayString() ?? "unresolved")
            .ToArray();
    }
}
