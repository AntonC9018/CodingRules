using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Testing;
using Roslynator.CSharp.Analysis;
using Roslynator.Formatting.CodeFixes.CSharp;
using Roslynator.Formatting.CSharp;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed partial class FormattingReuseTests
{
    private static readonly DiagnosticDescriptor Rcs1016 = new UseBlockBodyOrExpressionBodyAnalyzer()
        .SupportedDiagnostics.Single(descriptor => descriptor.Id == RoslynatorIds.BlockOrExpressionBody);

    private static readonly string GlobalConfig = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "CodingRules.globalconfig"));

    // Roslyn Testing populates CompilationOptions.SpecificDiagnosticOptions for every analyzer
    // rule, which shadows globalconfig severities; load it as root .editorconfig so its
    // severities apply and chained WithOption/WithSeverity calls merge cleanly on top.
    private static readonly string GlobalConfigAsEditorConfig = "root = true\n[*]\n"
        + string.Join("\n", GlobalConfig.Split('\n').Where(line =>
            !line.StartsWith("is_global", StringComparison.Ordinal)
            && !line.StartsWith("global_level", StringComparison.Ordinal)));

    private static AnalyzerTestBuilder<LeadingBooleanOperatorAnalyzer, DefaultVerifier> FormattingAnalyzers()
    {
        return Analyzers.For<LeadingBooleanOperatorAnalyzer>(Projects.Preview)
            .WithAdditionalAnalyzers(
                new AccessorListAnalyzer(),
                new UseBlockBodyOrExpressionBodyAnalyzer(),
                new UnsafeExpressionBodySuppressor(),
                new InitializerCallLayoutAnalyzer())
            .WithEditorConfig(GlobalConfigAsEditorConfig);
    }

    private static CodeFixTestBuilder<LeadingBooleanOperatorAnalyzer, LeadingBooleanOperatorCodeFixProvider, DefaultVerifier> FormattingFixes()
    {
        return Fixes.For<LeadingBooleanOperatorAnalyzer, LeadingBooleanOperatorCodeFixProvider>(Projects.Preview)
            .WithAdditionalAnalyzers(
                new AccessorListAnalyzer(),
                new UseBlockBodyOrExpressionBodyAnalyzer(),
                new UnsafeExpressionBodySuppressor(),
                new InitializerCallLayoutAnalyzer())
            .WithAdditionalCodeFixes(
                new AccessorListCodeFixProvider(),
                new ExpressionBodyCodeFixProvider(),
                new InitializerCallLayoutCodeFixProvider())
            .WithEditorConfig(GlobalConfigAsEditorConfig);
    }

    [Fact]
    public void EveryBundledConfigurableRuleIsExplicitlyConfigured()
    {
        Assert.Equal(new Version(4, 10, 0, 0), typeof(Compilation).Assembly.GetName().Version);
        var config = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "CodingRules.globalconfig"));
        var assemblies = new[]
        {
            typeof(AccessorListAnalyzer).Assembly,
            typeof(UseBlockBodyOrExpressionBodyAnalyzer).Assembly,
        };
        foreach (var assembly in assemblies)
        {
            var analyzers = assembly.GetTypes().Where(type => !type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type));
            foreach (var type in analyzers)
            {
                var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(type)!;
                foreach (var descriptor in analyzer.SupportedDiagnostics)
                {
                    if (descriptor.CustomTags.Contains(WellKnownDiagnosticTags.NotConfigurable)) continue;
                    var severity = descriptor.Id is RoslynatorIds.AccessorLayout or RoslynatorIds.BlockOrExpressionBody ? "warning" : "none";
                    Assert.Contains($"dotnet_diagnostic.{descriptor.Id}.severity = {severity}\n", config);
                }
            }
        }
    }

    [Fact]
    public void EveryBundledRuleIsExplained()
    {
        var lines = GlobalConfig.Split('\n');
        var unexplained = lines
            .Where((line, index) => line.StartsWith("dotnet_diagnostic.", StringComparison.Ordinal)
                && !lines[index - 1].StartsWith("# ", StringComparison.Ordinal));
        Assert.Empty(unexplained);
    }

    [Theory]
    [InlineData("&&")]
    [InlineData("||")]
    public async Task MovesOnlyExistingBooleanContinuationAndIsIdempotent(string op)
    {
        var outcome = await FormattingFixes()
            .WithSource($"class C {{ bool M(bool a, bool b) {{ return a {op}\n    b; }} }}")
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule)
            .Fix(LeadingBooleanOperatorAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains($"a\n    {op} b", outcome.Text);
    }

    [Theory]
    [InlineData("&&", "\n", "    ")]
    [InlineData("||", "\n", "    ")]
    [InlineData("&&", "\r\n", "\t")]
    [InlineData("||", "\r\n", "\t")]
    public async Task BooleanFixRemovesWhitespaceBeforeLineBreak(string op, string lineBreak, string indentation)
    {
        var outcome = await FormattingFixes()
            .WithSource($"class C {{ bool M(bool a, bool b) {{ return a \t{op} \t{lineBreak}{indentation}b; }} }}")
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule)
            .Fix(LeadingBooleanOperatorAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var expected = $"class C {{ bool M(bool a, bool b) {{ return a{lineBreak}{indentation}{op} b; }} }}";
        Assert.Equal(expected, outcome.Text);
    }

    [Theory]
    [InlineData("a && b")]
    [InlineData("a\n    && b")]
    [InlineData("a && // keep comment\n    b")]
    [InlineData("a /* keep comment */ &&\n    b")]
    [InlineData("a &&\n#if DEBUG\n    b\n#else\n    b\n#endif\n")]
    public async Task LeavesAcceptedOrUnsafeBooleanTrivia(string expression)
    {
        await Analyzers.For<LeadingBooleanOperatorAnalyzer>(Projects.Preview)
            .WithEditorConfig(GlobalConfigAsEditorConfig)
            .WithSource($"class C {{ bool M(bool a, bool b) => {expression}; }}")
            .RunAsync();
    }

    [Fact]
    public async Task LeavesArithmeticAndSingleLineBodiesAlone()
    {
        var outcome = await FormattingFixes()
            .WithSource("""
                class C
                {
                    int M(int a, int b) => a +
                        b;
                    int Simple() => 3;
                    int P => 3;
                    int A { get => 3; }
                    int Local() { int Value() => 3; return Value(); }
                    int Block() { return 3; }
                }
                """)
            // Only the multiline arrow, not the '+' placement.
            .ExpectDiagnostic(RoslynatorIds.BlockOrExpressionBody)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("a +\n", outcome.Text);
    }

    [Fact]
    public async Task CompactsGetInitAndRespectsCommentsDirectivesAndAttributes()
    {
        var outcome = await FormattingFixes()
            .WithSource("""
                class C
                {
                    public int Value
                    {
                        get;
                        init;
                    }
                    public int Comment
                    {
                        get; // retain
                        init;
                    }
                    public int Directive
                    {
                #if DEBUG
                        get;
                #else
                        get;
                #endif
                        init;
                    }
                    public int Attribute
                    {
                        [System.Obsolete] get;
                        init;
                    }
                }
                """)
            .ExpectDiagnostic(RoslynatorIds.AccessorLayout)
            .Fix(RoslynatorIds.AccessorLayout).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("Value { get; init; }", outcome.Text);
        Assert.Contains("get; // retain", outcome.Text);
    }

    [Fact]
    public async Task ConvertsMultilineMethodLocalPropertyAndAccessorWithComments()
    {
        var outcome = await FormattingFixes()
            .WithSource("""
                class C
                {
                    int M() => System.Math.Abs(
                        -1); // method
                    void V() => System.Console.WriteLine(
                        1);
                    int P => System.Math.Abs(
                        -2);
                    int A
                    {
                        get => System.Math.Abs(
                            -3);
                        set => System.Console.WriteLine(
                            value);
                    }
                    int L()
                    {
                        int Local() => System.Math.Abs(
                            /* argument */ -4);
                        return Local();
                    }
                }
                """)
            .ExpectDiagnosticCount(Rcs1016, 6)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        Assert.Empty(root.DescendantNodes().OfType<ArrowExpressionClauseSyntax>());
        Assert.Contains("// method", outcome.Text);
        Assert.Contains("/* argument */", outcome.Text);
        Assert.Contains("return System.Math.Abs(", outcome.Text);
        Assert.DoesNotContain("return System.Console.WriteLine", outcome.Text);
    }

    [Theory]
    [InlineData("method", 3, "    ", "\n")]
    [InlineData("property", 4, "    ", "\n")]
    [InlineData("accessor", 4, "    ", "\n")]
    [InlineData("method", 3, "  ", "\n")]
    [InlineData("property", 4, "  ", "\n")]
    [InlineData("accessor", 4, "  ", "\n")]
    [InlineData("method", 3, "\t", "\r\n")]
    [InlineData("property", 4, "\t", "\r\n")]
    [InlineData("accessor", 4, "\t", "\r\n")]
    public async Task IndentsExpressionContinuationsInsideNewBlocks(string host, int levels, string indentation,
        string lineBreak)
    {
        var member = host switch
        {
            "method" => "    int M() => System.Math.Abs(\n        -1);",
            "property" => "    int P => System.Math.Abs(\n        -1);",
            "accessor" => "    int P\n    {\n        get => System.Math.Abs(\n            -1);\n    }",
            _ => throw new InvalidOperationException(host),
        };
        var source = ("class C\n{\n" + member + "\n}").Replace("    ", indentation).Replace("\n", lineBreak);
        var style = indentation == "\t" ? "tab" : "space";
        var size = indentation == "\t" ? "4" : indentation.Length.ToString();
        var endOfLine = lineBreak == "\r\n" ? "crlf" : "lf";
        var outcome = await FormattingFixes()
            .WithOption("indent_style", style)
            .WithOption("indent_size", size)
            .WithOption("tab_width", "4")
            .WithOption("end_of_line", endOfLine)
            .WithSource(source)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Equal(string.Concat(Enumerable.Repeat(indentation, levels)) + "-1);",
            Assert.Single(outcome.Text.Split([lineBreak], StringSplitOptions.None).Where(line => line.Trim() == "-1);")));
        if (lineBreak == "\r\n")
        {
            Assert.DoesNotContain("\n", outcome.Text.Replace("\r\n", ""));
        }
    }

    [Fact]
    public async Task IndentationPreservesRawAndInterpolatedStringValues()
    {
        await FormattingFixes()
            .WithSource(""""
                public class C
                {
                    public static string Run() => string.Concat(
                        """
                        raw
                          text
                        """,
                        $"""
                        interpolated {1}
                          content
                        """);
                }
                """")
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task IndentsCommentsWithinTheConvertedExpression()
    {
        var outcome = await FormattingFixes()
            .WithSource("""
                class C
                {
                    int M() => System.Math.Max(
                        /* first */ 1,
                        // second
                        2);
                }
                """)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("\n            /* first */ 1,\n            // second\n            2);", outcome.Text);
    }

    [Theory]
    [InlineData("method", "/* preserve this explanation */ ")]
    [InlineData("method", "// preserve this explanation\n        ")]
    [InlineData("property", "/* preserve this explanation */ ")]
    [InlineData("property", "// preserve this explanation\n        ")]
    [InlineData("accessor", "/* preserve this explanation */ ")]
    [InlineData("accessor", "// preserve this explanation\n        ")]
    public async Task LeavesArrowCommentsExactlyIntact(string host, string comment)
    {
        var expression = $"=> {comment}System.Math.Abs(\n        -1);";
        var member = host switch
        {
            "method" => $"int M() {expression}",
            "property" => $"int P {expression}",
            "accessor" => $"int P {{ get {expression} }}",
            _ => throw new InvalidOperationException(host),
        };
        var source = $"class C {{ {member} }}";

        // The bundled fixer loses arrow trivia: these bodies must stay excluded.
        await Fixes.For<UseBlockBodyOrExpressionBodyAnalyzer, ExpressionBodyCodeFixProvider>(Projects.Preview)
            .WithEditorConfig(GlobalConfigAsEditorConfig)
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(RoslynatorIds.BlockOrExpressionBody)
            .ExpectNoFix(RoslynatorIds.BlockOrExpressionBody)
            .RunAsync();

        var suppressed = await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .RunAsync();

        Assert.Empty(suppressed.Diagnostics);
    }

    [Fact]
    public async Task LeavesCustomAsyncMethodAndLocalFunctionCompilableAndIdempotent()
    {
        var source = ConsumerFixture.Read("Formatting", "TaskLike.cs");

        var methodBody = TestSpan.Create("=> await Task.FromResult(\n        1)");
        var localBody = TestSpan.Create("=> await Task.FromResult(\n            2)");
        await Fixes.For<UseBlockBodyOrExpressionBodyAnalyzer, ExpressionBodyCodeFixProvider>(Projects.Preview)
            .WithEditorConfig(GlobalConfigAsEditorConfig)
            .WithSource(source.Mark(methodBody).Mark(localBody))
            .ExpectCompiles()
            .ExpectDiagnostic(Rcs1016, methodBody)
            .ExpectDiagnostic(Rcs1016, localBody)
            .ExpectNoFix(Rcs1016, methodBody)
            .ExpectNoFix(Rcs1016, localBody)
            .RunAsync();

        var suppressed = await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .RunAsync();

        Assert.Empty(suppressed.Diagnostics);
    }

    [Theory]
    [InlineData("System.Threading.Tasks.Task<int>", "FromResult")]
    [InlineData("System.Threading.Tasks.ValueTask<int>", "FromResult")]
    [InlineData("System.Threading.Tasks.Task", "Delay")]
    [InlineData("System.Threading.Tasks.ValueTask", "Delay")]
    [InlineData("void", "Delay")]
    public async Task StillConvertsSupportedAsyncMethodsAndLocalFunctions(string returnType, string operation)
    {
        var expression = $"await System.Threading.Tasks.Task.{operation}(\n        1)";
        var outcome = await FormattingFixes()
            .WithSource($$"""
                class C
                {
                    async {{returnType}} M() => {{expression}};
                    void Host()
                    {
                        async {{returnType}} Local() => {{expression}};
                    }
                }
                """)
            .ExpectCompiles()
            .ExpectDiagnosticCount(Rcs1016, 2)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Empty((await outcome.Document.GetSyntaxRootAsync())!.DescendantNodes().OfType<ArrowExpressionClauseSyntax>());
    }

    [Fact]
    public async Task ConvertsOtherArrowHostsRefReturnsAndThrowsWithoutChangingCompilation()
    {
        var outcome = await FormattingFixes()
            .WithSource("""
                class C
                {
                    int storage;
                    public C() => System.Console.WriteLine(
                        1);
                    ~C() => System.Console.WriteLine(
                        2);
                    public int this[int index] => System.Math.Abs(
                        index);
                    public static C operator +(C left, C right) => new C(
                        );
                    public static implicit operator int(C value) => System.Math.Abs(
                        -1);
                    public int Value
                    {
                        get { return storage; }
                        init => System.Console.WriteLine(
                            value);
                    }
                    public event System.Action Changed
                    {
                        add => System.Console.WriteLine(
                            value);
                        remove => System.Console.WriteLine(
                            value);
                    }
                    public ref int Reference() => ref (true
                        ? ref storage : ref storage);
                    public int Throw() => throw new System.InvalidOperationException(
                        "message");
                }
                """)
            .ExpectCompiles()
            .ExpectDiagnosticCount(Rcs1016, 10)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Empty((await outcome.Document.GetSyntaxRootAsync())!.DescendantNodes().OfType<ArrowExpressionClauseSyntax>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(RoslynatorIds.BlockOrExpressionBody + ".UseBlockBody")]
    public async Task ExportedFixAllSkipsUnsafeDiagnosticsAndStillFixesSafeBodies(string? equivalenceKey)
    {
        var fixture = ConsumerFixture.Read("Formatting", "TaskLike.cs");
        var source = fixture + "\n" + """
            class C
            {
                int Unsafe() => /* preserve */ System.Math.Abs(
                    -1);
                int Safe() => System.Math.Abs(
                    -2);
            }
            """;
        var unsuppressed = await Analyzers.For<UseBlockBodyOrExpressionBodyAnalyzer>(Projects.Preview)
            .WithEditorConfig(GlobalConfigAsEditorConfig)
            .WithSource(source)
            .ExpectDiagnosticCount(Rcs1016, 4)
            .RunAsync();

        var withSuppressor = await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .RunAsync();

        Assert.Single(withSuppressor.Diagnostics.Where(diagnostic => !diagnostic.IsSuppressed));

        var provider = new ExpressionBodyCodeFixProvider();
        var context = new FixAllContext(
            unsuppressed.Document,
            provider,
            FixAllScope.Document,
            equivalenceKey,
            provider.FixableDiagnosticIds,
            new KnownDiagnostics(unsuppressed.Diagnostics),
            CancellationToken.None);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        Assert.NotNull(action);
        var operations = await action.GetOperationsAsync(CancellationToken.None);
        var operation = Assert.Single(operations.OfType<ApplyChangesOperation>());
        var changed = operation.ChangedSolution.GetDocument(unsuppressed.Document.Id)!;
        var text = (await changed.GetTextAsync()).ToString();
        Assert.StartsWith(fixture, text);
        Assert.Contains("Unsafe() => /* preserve */", text);
        Assert.DoesNotContain("Safe() =>", text);

        var afterFix = await FormattingFixes()
            .WithSource(text)
            .ExpectCompiles()
            .RunAsync();

        Assert.Empty(afterFix.Diagnostics.Where(diagnostic => !diagnostic.IsSuppressed));
    }

    [Fact]
    public async Task LeavesDirectiveContainingArrowAndGeneratedCode()
    {
        await FormattingAnalyzers()
            .WithSource("""
                class C
                {
                    int P => System.Math.Abs(
                #if DEBUG
                        -1
                #else
                        -2
                #endif
                    );
                }
                """)
            .RunAsync();

        await FormattingAnalyzers()
            .WithSource("// <auto-generated/>\nclass C { bool M(bool a, bool b) => a &&\n    b; }")
            .RunAsync();
    }

    [Fact]
    public async Task BooleanFixPreservesCrLfTabsAndShortCircuitEffects()
    {
        var source = """
            public class C
            {
                public static string Run()
                {
                    string trace = "";
                    bool Check(bool value)
                    {
                        trace += value ? "T" : "F";
                        return value;
                    }
                    bool first = Check(false) &&
                        Check(true);
                    bool second = Check(true) ||
                        Check(false);
                    return trace;
                }
            }
            """;
        source = source.Replace("\n", "\r\n").Replace("    ", "\t");
        var outcome = await FormattingFixes()
            .WithSource(source)
            .ExpectDiagnosticCount(LeadingBooleanOperatorAnalyzer.Rule, 2)
            .ExpectOutput("FT")
            .Fix(LeadingBooleanOperatorAnalyzer.Rule).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("Check(false)\r\n\t\t\t&& Check(true)", outcome.Text);
        Assert.Contains("Check(true)\r\n\t\t\t|| Check(false)", outcome.Text);
        Assert.DoesNotContain("\n", outcome.Text.Replace("\r\n", ""));
    }

    [Fact]
    public async Task FormatterAndSecondFixPassConverge()
    {
        var outcome = await FormattingFixes()
            .WithSource("""
                class C
                {
                    public int Value
                    {
                        get;
                        init;
                    }
                    bool M(bool a, bool b) => a &&
                        b;
                }
                """)
            .Fix(RoslynatorIds.AccessorLayout).OnSingle()
            .Fix(LeadingBooleanOperatorAnalyzer.Rule).OnSingle()
            .Fix(Rcs1016).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var formatted = await Formatter.FormatAsync(outcome.Document);
        var text = (await formatted.GetTextAsync()).ToString();
        await FormattingAnalyzers()
            .WithSource(text)
            .RunAsync();

        var repeated = await Formatter.FormatAsync(formatted);
        Assert.Equal(text, (await repeated.GetTextAsync()).ToString());
    }

    [Fact]
    public async Task ConsumerCanOverrideSeverityAndMustResolveConflictingFormatterOption()
    {
        const string source = "class C\n{\n    public int Value\n    {\n        get;\n        init;\n    }\n}";
        await FormattingFixes()
            .WithOption("csharp_preserve_single_line_blocks", "false")
            .WithSource(source)
            .ExpectDiagnostic(RoslynatorIds.AccessorLayout)
            .Fix(RoslynatorIds.AccessorLayout).OnSingle()
            .ExpectDiagnostic(RoslynatorIds.AccessorLayout)
            .RunAsync();

        var supported = await FormattingFixes()
            .WithOption("csharp_preserve_single_line_blocks", "true")
            .WithSource(source)
            .ExpectDiagnostic(RoslynatorIds.AccessorLayout)
            .Fix(RoslynatorIds.AccessorLayout).OnSingle()
            .ExpectNoDiagnostics()
            .RunAsync();

        var formatted = await Formatter.FormatAsync(supported.Document);
        await FormattingAnalyzers()
            .WithOption("csharp_preserve_single_line_blocks", "true")
            .WithSource((await formatted.GetTextAsync()).ToString())
            .RunAsync();

        await FormattingAnalyzers()
            .WithSeverity(RoslynatorIds.AccessorLayout, ReportDiagnostic.Suppress)
            .WithSource(source)
            .RunAsync();
    }
}
