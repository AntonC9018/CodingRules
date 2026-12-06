using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Formatting;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed partial class FormattingReuseTests
{
    [Fact]
    public async Task ExpandsSingleMemberInitializer()
    {
        const string source = "class C { C Value = new() { Number = 1 }; public int Number; }";

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("new()\n", outcome.Text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task LeadingCommentDoesNotPushSingleMemberInitializerAcrossTheLine()
    {
        const string source = "class C { public int Value; void Use(C x) {} void M() { Use(\n    /* keep */ new C { Value = 1 }); } }";

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("/* keep */", outcome.Text);
        Assert.DoesNotContain("/* keep */ new", outcome.Text);
        Assert.DoesNotContain(new string(' ', 30) + "{", outcome.Text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Theory]
    [InlineData("new()", "new()")]
    [InlineData("new Payload()", "new Payload()")]
    public async Task ExpandsPinnedA1InitializerAndJoinsSoleConstruction(string creation, string expectedCreation)
    {
        var source = $$"""
            class Payload { public int Context; public int AppTask; public int Services; }
            class C
            {
                void ExecuteTask(Payload value) { }
                void Run(int context, int option, int services)
                {
                    ExecuteTask(
                        {{creation}} { Context = context, AppTask = option, Services = services, });
                }
            }
            """;

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ArgumentRule)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .Fix(InitializerCallLayoutAnalyzer.ArgumentRule).OnSingle()
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains($$"""
                    ExecuteTask({{expectedCreation}}
                    {
                        Context = context,
                        AppTask = option,
                        Services = services,
                    });
            """, outcome.Text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task FormatsPinnedHandlerRequestsWithoutExtractingInitializerValues()
    {
        // Reduced AppTasks.cs:73/127 cases at ScheduleLib 12e601e7b62511bdecc44e280407fee12147b230.
        const string source = """
            using System.Text;
            using System.Threading;
            using System.Threading.Tasks;
            class OutputDirectoryFilesProvider(object directory) { }
            class Request
            {
                public OutputDirectoryFilesProvider FilesProvider = null!;
                public CancellationToken CancellationToken;
                public string[] Groups = [];
                public StringBuilder StringBuilder = null!;
            }
            class Handler
            {
                public Task Run(Request request) { return Task.CompletedTask; }
            }
            class C
            {
                public object OutputDirectory = new();
                public CancellationToken CancellationToken;
                async Task M(C c, Handler handler, StringBuilder sb)
                {
                    await handler.Run(
                        new()
                        {
                            FilesProvider = new OutputDirectoryFilesProvider(c.OutputDirectory),
                            CancellationToken = c.CancellationToken,
                        });
                    await handler.Run(new() { Groups = ["IA2401", "I2301"], StringBuilder = sb, });
                }
            }
            """;

        var beforeOperations = await OperationFindings(source);
        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ArgumentRule)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .Fix(InitializerCallLayoutAnalyzer.ArgumentRule).OnSingle()
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("""
                    await handler.Run(new()
                    {
                        FilesProvider = new OutputDirectoryFilesProvider(c.OutputDirectory),
                        CancellationToken = c.CancellationToken,
                    });
                    await handler.Run(new()
                    {
                        Groups = ["IA2401", "I2301"],
                        StringBuilder = sb,
                    });
            """, outcome.Text);
        Assert.Equal(beforeOperations, await OperationFindings(outcome.Text));
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task JoinsPinnedExplicitDelegateConstructorWithoutChangingLambda()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            class DelegateUpdater<T>(Action<object, T> update) { }
            class C
            {
                void Run<T>(List<DelegateUpdater<T>> updates)
                {
                    updates.Add(
                        new DelegateUpdater<T>((sp, value) =>
                        {
                            object? current = value;
                            Console.WriteLine(current);
                        }));
                }
            }
            """;

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ArgumentRule)
            .Fix(InitializerCallLayoutAnalyzer.ArgumentRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        // Reuse Roslyn's lambda indentation after joining the constructor.
        Assert.Contains("""
                    updates.Add(new DelegateUpdater<T>((sp, value) =>
                        {
                            object? current = value;
                            Console.WriteLine(current);
                        }));
            """, outcome.Text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Fact]
    public async Task NestedInitializersAndCommentsKeepTokenTextAndEvaluationOrder()
    {
        const string source = """
            public class Payload
            {
                public int A;
                public int B;
                public Payload? Child;
            }
            public class C
            {
                public static string Run()
                {
                    string trace = "";
                    int Next(int n) { trace += n; return n; }
                    void Use(Payload p) { trace += p.Child!.B; }
                    Use(
                        new() { A = Next(1), /* between */ Child = new Payload { A = Next(2), B = Next(3) }, B = Next(4), /* trailing */ });
                    return trace;
                }
            }
            """;

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectOutput("12343")
            .Fix(InitializerCallLayoutAnalyzer.ArgumentRule).OnSingle()
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnEach()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("/* between */", outcome.Text);
        Assert.Contains("/* trailing */", outcome.Text);
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Theory]
    [InlineData("\n", "    ")]
    [InlineData("\r\n", "\t")]
    public async Task InitializerFixUsesConsumerIndentationAndLineEndings(string newline, string indentation)
    {
        var source = "class C\n{\n    public int A;\n    public int B;\n    void M()\n    {\n        Use(new C { A = 1, B = 2 });\n    }\n    void Use(C c) { }\n}";
        source = source.Replace("    ", indentation).Replace("\n", newline);
        var style = indentation == "\t" ? "tab" : "space";
        var config = $"root = true\n[*]\nindent_style = {style}\nindent_size = 4\ntab_width = 4\nend_of_line = {(newline == "\n" ? "lf" : "crlf")}\n";

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .WithEditorConfig(config)
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains(newline + string.Concat(Enumerable.Repeat(indentation, 3)) + "A = 1,", outcome.Text);
        if (newline == "\r\n")
        {
            Assert.DoesNotContain("\n", outcome.Text.Replace("\r\n", ""));
        }

        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Theory]
    [InlineData("Use(new C());")]
    [InlineData("Use(new()\n        {\n            A = 1, // first\n            B = 2,\n        });")]
    [InlineData("Use( // keep explanation\n            new C());")]
    [InlineData("Use(\n            /* keep explanation */ new C());")]
    [InlineData("Use(value:\n            new C());")]
    [InlineData("Use(\n            new C(), 1);")]
    [InlineData("Use(\n            Factory());")]
    [InlineData("new C(\n            new C());")]
    public async Task AcceptsAdjacentConstructorsAndLeavesOtherArgumentPolicies(string statement)
    {
        var source = $$"""
            class C
            {
                public int A;
                public int B;
                public C() { }
                public C(C value) { }
                void Use(C value, int other = 0) { }
                C Factory() { return new C(); }
                void M()
                {
                    {{statement}}
                }
            }
            """;

        await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task KeepsLineCommentsDirectivesGeneratedCodeAndStringValues()
    {
        const string source = """"
            public class C
            {
                public string A = "";
                public string B = "";
                public static string Run()
                {
                    var p = new C { A = """
                        raw
                          text
                        """, // retain line comment
                        B = @"verbatim
                text" };
                    return p.A + p.B;
                }
            }
            """";

        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("// retain line comment", outcome.Text);
        await AssertStableInitializerLayout(source, outcome.Document);

        await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource("""
                class C
                {
                    int A; int B;
                    C M() { return new C {
                #if DEBUG
                        A = 1,
                #else
                        A = 2,
                #endif
                        B = 3 }; }
                }
                """)
            .RunAsync();

        await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource("// <auto-generated/>\nclass C { int A; int B; C M() { return new C { A=1, B=2 }; } }")
            .RunAsync();
    }

    [Fact]
    public async Task FormattingDoesNotAddNamedStepRequirementsForInitializerValues()
    {
        const string source = """
            using System;
            class C
            {
                public TimeSpan Duration;
                public int Value;
                void Use(C value) { }
                void M()
                {
                    Use(new() { Duration = TimeSpan.FromMinutes(90), Value = 1 });
                }
            }
            """;

        // A1 must neither add operation findings nor extract these deliberately
        // inline values. CR0300's argument policy is independent of the #19 fix.
        var before = await OperationFindings(source);
        var outcome = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .Fix(InitializerCallLayoutAnalyzer.InitializerRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Equal(before, await OperationFindings(outcome.Text));
        await AssertStableInitializerLayout(source, outcome.Document);
    }

    [Theory]
    [InlineData("capture", false)]
    [InlineData("capture", true)]
    [InlineData("capture-join", false)]
    [InlineData("capture-join", true)]
    [InlineData("constructor", false)]
    [InlineData("constructor", true)]
    [InlineData("downstream-expand", false)]
    [InlineData("downstream-expand", true)]
    [InlineData("downstream-join", false)]
    [InlineData("downstream-join", true)]
    public async Task InitializerLayoutPreservesCallerInformation(string scenario, bool fixAll)
    {
        var statement = scenario switch
        {
            "capture" => "return Capture(new Payload { A = 1, B = 2 });",
            "capture-join" => "return Capture(Identity(\n            new Payload(line: 0)));",
            "constructor" => "Use(\n            new Payload()); return result;",
            "downstream-expand" => "Use(new Payload(line: 0) { A = 1, B = 2 }); return Later();",
            _ => "Use(\n            new Payload(line: 0)); return Later();",
        };
        var laterReturn = scenario.StartsWith("downstream", StringComparison.Ordinal) ? "Line()" : "\"unused\"";
        var rawSource = $$"""
            using System.Runtime.CompilerServices;
            public class Payload
            {
                public int A;
                public int B;
                public int Line;
                public Payload([CallerLineNumber] int line = 0) { Line = line; }
            }
            public class C
            {
                static string result = "";
                static void Use(Payload value) { result = value.Line.ToString(); }
                static Payload Identity(Payload value) { return value; }
                static string Capture(Payload value, [CallerArgumentExpression("value")] string expression = "") { return expression; }
                public static string Run()
                {
                    {{statement}}
                }
                static string Later()
                {
                    return {{laterReturn}};
                }
                static string Line([CallerLineNumber] int line = 0) { return line.ToString(); }
            }
            """;

        var rule = scenario is "capture" or "downstream-expand"
            ? InitializerCallLayoutAnalyzer.InitializerRule
            : InitializerCallLayoutAnalyzer.ArgumentRule;

        var original = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(rawSource)
            .ExpectDiagnostic(rule)
            .ExpectFixes(rule, null)
            .RunAsync();

        if (!fixAll)
        {
            return;
        }

        var changed = await ExportedInitializerFixAll(original.Document, original.Diagnostics, rule.Id);
        Assert.Equal(original.Text, (await changed.GetTextAsync()).ToString());
        var repeated = await ExportedInitializerFixAll(changed, original.Diagnostics, rule.Id);
        Assert.Equal(original.Text, (await repeated.GetTextAsync()).ToString());
    }

    [Theory]
    [InlineData("CR0801")]
    [InlineData("CR0802")]
    public async Task InitializerFixAllSkipsUnsafeSitesAndStillFormatsSafeSites(string id)
    {
        const string source = """
            using System.Runtime.CompilerServices;
            public class Payload { public int A; public int B; }
            public class C
            {
                static void Use(Payload value) { }
                static string Capture(Payload value, [CallerArgumentExpression("value")] string expression = "") { return expression; }
                public static string Run()
                {
                    var expression = Capture(new Payload { A = 1, B = 2 });
                    Use(
                        new Payload { A = 3, B = 4 });
                    return expression;
                }
            }
            """;

        var original = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectOutput("new Payload { A = 1, B = 2 }")
            .RunAsync();

        // CLI hosts may have no action key when their first diagnostic is unsafe.
        var changed = await ExportedInitializerFixAll(original.Document, original.Diagnostics, id, null);
        var text = (await changed.GetTextAsync()).ToString();
        Assert.Contains("Capture(new Payload { A = 1, B = 2 })", text);
        if (id == "CR0801")
        {
            Assert.Contains("A = 3,\n", text);
        }
        else
        {
            Assert.Contains("Use(new Payload", text);
        }

        var expectedInitializerCount = id == "CR0801" ? 1 : 2;
        var expectedArgumentCount = id == "CR0801" ? 1 : 0;

        var after = await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource(text)
            .ExpectOutput("new Payload { A = 1, B = 2 }")
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.InitializerRule, expectedInitializerCount)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ArgumentRule, expectedArgumentCount)
            .RunAsync();

        var repeated = await ExportedInitializerFixAll(changed, after.Diagnostics, id, null);
        Assert.Equal(text, (await repeated.GetTextAsync()).ToString());
    }

    [Theory]
    [InlineData("CR0801")]
    [InlineData("CR0802")]
    public async Task ExportedInitializerFixAllHandlesMultipleSitesAndConsumerSeverity(string id)
    {
        const string source = """
            class C
            {
                int A;
                int B;
                void Use(C value) { }
                void M()
                {
                    Use(
                        new() { A = 1, B = 2 });
                    Use(
                        new C { A = 3, B = 4 });
                }
            }
            """;

        var original = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.InitializerRule, 2)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ArgumentRule, 2)
            .RunAsync();

        var provider = new InitializerCallLayoutCodeFixProvider();
        // The CLI groups both IDs under this provider and reuses the selected
        // action's key when fixing the other ID. Exercise that shared key.
        var otherDiagnostic = original.Diagnostics.First(diagnostic => diagnostic.Id != id);
        var actions = new List<CodeAction>();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(original.Document, otherDiagnostic,
            (action, _) => actions.Add(action), CancellationToken.None));
        var key = Assert.Single(actions).EquivalenceKey;

        var changed = await ExportedInitializerFixAll(original.Document, original.Diagnostics, id, key);
        var changedText = (await changed.GetTextAsync()).ToString();
        var remainingRule = id == "CR0801"
            ? InitializerCallLayoutAnalyzer.ArgumentRule
            : InitializerCallLayoutAnalyzer.InitializerRule;

        var after = await Fixes.For<InitializerCallLayoutAnalyzer, InitializerCallLayoutCodeFixProvider>(Projects.Preview)
            .WithSource(changedText)
            .ExpectDiagnosticCount(remainingRule, 2)
            .Fix(remainingRule).OnEach()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        await AssertStableInitializerLayout(source, after.Document);

        await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource(source)
            .WithEditorConfig($"root = true\n[*]\ndotnet_diagnostic.{id}.severity = none\n")
            .ExpectDiagnosticCount(remainingRule, 2)
            .RunAsync();
    }

    [Fact]
    public async Task StandardFormatterAndRcs0053DoNotCloseThePinnedGaps()
    {
        const string source = """
            class C
            {
                int A;
                int B;
                void Use(C value) { }
                void M()
                {
                    Use(new() { A = 1, B = 2 });
                    Use(
                        new C
                        {
                            A = 1,
                            B = 2,
                        });
                }
            }
            """;
        const string config = "root = true\n[*]\ncsharp_preserve_single_line_blocks = true\ncsharp_new_line_before_members_in_object_initializers = true\ndotnet_diagnostic.RCS0053.severity = warning\n";

        var original = await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource(source)
            .WithEditorConfig(config)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ArgumentRule)
            .RunAsync();

        var formatted = await Formatter.FormatAsync(original.Document);
        var formattedText = (await formatted.GetTextAsync()).ToString();
        Assert.Contains("Use(new() { A = 1, B = 2 });", formattedText);

        var upstream = typeof(Roslynator.Formatting.CSharp.AccessorListAnalyzer).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type))
            .Select(type => (DiagnosticAnalyzer)Activator.CreateInstance(type)!)
            .Single(analyzer => analyzer.SupportedDiagnostics.Any(rule => rule.Id == "RCS0053"));

        await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource(formattedText)
            .WithEditorConfig(config)
            .WithAdditionalAnalyzers(upstream)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.ArgumentRule)
            .RunAsync();
    }

    private static async Task<Document> ExportedInitializerFixAll(
        Document document, ImmutableArray<Diagnostic> diagnostics, string id, string? key = nameof(InitializerCallLayoutCodeFixProvider))
    {
        var provider = new InitializerCallLayoutCodeFixProvider();
        var matching = diagnostics.Where(diagnostic => diagnostic.Id == id).ToImmutableArray();
        var context = new FixAllContext(document, provider, FixAllScope.Document, key,
            new[] { id }, new KnownDiagnostics(matching), CancellationToken.None);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        if (action is null)
        {
            return document;
        }

        var operations = await action.GetOperationsAsync(CancellationToken.None);
        return operations.OfType<ApplyChangesOperation>().SingleOrDefault()?.ChangedSolution.GetDocument(document.Id) ?? document;
    }

    private static async Task<string[]> OperationFindings(string source)
    {
        var outcome = await Fixes.StatementOperations()
            .WithSource(source)
            .ExpectCompiles()
            .RunAsync();
        var root = (await outcome.Document.GetSyntaxRootAsync())!;
        return outcome.Diagnostics
            .Select(diagnostic => diagnostic.Id + ":" + string.Concat(root.FindNode(diagnostic.Location.SourceSpan)
                .DescendantTokens().Select(token => token.Text)))
            .ToArray();
    }

    private static async Task AssertStableInitializerLayout(string originalSource, Document changed)
    {
        var originalRoot = await Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
            originalSource, (Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)changed.Project.ParseOptions!).GetRootAsync();
        var before = originalRoot.DescendantTokens().Select(token => (token.RawKind, token.Text));
        var formatted = await Formatter.FormatAsync(changed);
        var formattedText = (await formatted.GetTextAsync()).ToString();
        var after = (await formatted.GetSyntaxRootAsync())!.DescendantTokens().Select(token => (token.RawKind, token.Text));
        Assert.Equal(before, after);

        await Analyzers.For<InitializerCallLayoutAnalyzer>(Projects.Preview)
            .WithSource(formattedText)
            .RunAsync();

        var repeated = await Formatter.FormatAsync(formatted);
        Assert.Equal(formattedText, (await repeated.GetTextAsync()).ToString());
    }

    private static async Task AssertStableLayout(Document original, Document changed)
    {
        var before = (await original.GetSyntaxRootAsync())!.DescendantTokens().Select(token => (token.RawKind, token.Text));
        var after = (await changed.GetSyntaxRootAsync())!.DescendantTokens().Select(token => (token.RawKind, token.Text));
        Assert.Equal(before, after);
        await StatementOperationTestFixture.Compiles(await StatementOperationTestFixture.Reparse(changed));
        Assert.Empty(await Diagnostics(changed));
        var repeated = await Formatter.FormatAsync(await FixAll(changed));
        Assert.Equal((await changed.GetTextAsync()).ToString(), (await repeated.GetTextAsync()).ToString());
    }
}
