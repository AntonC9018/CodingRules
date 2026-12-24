using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SwitchSectionBracesTests
{
    [Fact]
    public async Task KeepsCommentsAndLayout()
    {
        await FixesAll(
            """
            // About one and two.
            case 1:
            case 2: // Label
                // First
                System.Console.WriteLine(
                    kind);
                break; // Last

            // About three.
            case 3: return;
            case 4: System.Console.WriteLine(); break;
            default:
                break;
            // End
            """,
            """
            // About one and two.
            case 1:
            case 2: // Label
            {
                // First
                System.Console.WriteLine(
                    kind);
                break; // Last
            }

            // About three.
            case 3:
            {
                return;
            }
            case 4:
            {
                System.Console.WriteLine();
                break;
            }
            default:
            {
                break;
            }
            // End
            """);
    }

    [Fact]
    public async Task KeepsContinuationLinesNextToTheirStatement()
    {
        await FixesAll(
            """
            case 1:
                if (kind > 1
                    && kind < 3) return;
                break;
            case 2: if (kind > 1
                        && kind < 3) return;
                break;
            default: System.Console.WriteLine(); System.Console.WriteLine(
                                                     kind);
                break;
            """,
            """
            case 1:
            {
                if (kind > 1
                    && kind < 3) return;
                break;
            }
            case 2:
            {
                if (kind > 1
                    && kind < 3) return;
                break;
            }
            default:
            {
                System.Console.WriteLine();
                System.Console.WriteLine(
                    kind);
                break;
            }
            """);
    }

    [Fact]
    public async Task MovesAPlainExitIntoTheExistingBlock()
    {
        await FixesAll(
            """
            case 1:
            {
                System.Console.WriteLine();
                // Inside
            } // After

            // Before
            break; // Last
            case 2:
            {
                System.Console.WriteLine();
            }

            return;
            default: { System.Console.WriteLine(); } break;
            """,
            """
            case 1:
            {
                System.Console.WriteLine();
                // Inside
                // After

                // Before
                break; // Last
            }
            case 2:
            {
                System.Console.WriteLine();
                return;
            }
            default:
            {
                System.Console.WriteLine();
                break;
            }
            """);
    }

    [Fact]
    public async Task KeepsABlockThatMoreStatementsFollow()
    {
        await FixesAll(
            """
            case 1:
            {
                System.Console.WriteLine();
            }
            System.Console.WriteLine();
            break;
            """,
            """
            case 1:
            {
                {
                    System.Console.WriteLine();
                }
                System.Console.WriteLine();
                break;
            }
            """);
    }

    [Fact]
    public async Task FixesNestedSwitchesInOnePass()
    {
        await FixesAll(
            """
            case 1:
                switch (kind)
                {
                    case 2:
                        return;
                }
                break;
            """,
            """
            case 1:
            {
                switch (kind)
                {
                    case 2:
                    {
                        return;
                    }
                }
                break;
            }
            """);
    }

    /// <summary>The value after the block would be computed before the resource is disposed.</summary>
    [Fact]
    public async Task KeepsAReturnedValueOutsideTheExistingBlock()
    {
        var label = TestSpan.Create("default:");
        await SwitchSections()
            .WithSource($$"""
                public sealed class C : System.IDisposable
                {
                    static string trace = "";
                    public void Dispose() => trace += "disposed";
                    static string M(int kind)
                    {
                        switch (kind)
                        {
                            {{label}}
                            {
                                using var resource = new C();
                            }
                            return trace;
                        }
                    }
                    public static string Run() => M(1);
                }
                """)
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, label)
            .Fix(SwitchSectionBracesAnalyzer.Rule).On(label)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("int value = 1; break;", "value = 2; break;")]
    [InlineData("int.TryParse(\"1\", out var value); break;", "value = 2; break;")]
    [InlineData("break; void Local<T>() { }", "Local<int>(); break;")]
    [InlineData("next: break;", "goto next;")]
    public async Task ReportsWithoutAFixWhenAnotherSectionUsesADeclaration(string declaration, string use)
    {
        var first = TestSpan.Create("case 1:");
        var second = TestSpan.Create("default:");
        // Without the declaration, the name would mean the field.
        await SwitchSections()
            .WithSource(Switch($"{first} {declaration} {second} {use}", "static int value;"))
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, first)
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, second)
            .ExpectNoFix(SwitchSectionBracesAnalyzer.Rule, first)
            .Fix(SwitchSectionBracesAnalyzer.Rule).On(second)
            .ExpectCompiles()
            .RunAsync();
    }

    [Fact]
    public async Task FixesSectionsThatDeclareTheirOwnNames()
    {
        await FixesAll(
            """
            case 1:
                var first = kind;
                System.Console.WriteLine(first);
                break;
            default:
                var second = kind;
                System.Console.WriteLine(second);
                break;
            """,
            """
            case 1:
            {
                var first = kind;
                System.Console.WriteLine(first);
                break;
            }
            default:
            {
                var second = kind;
                System.Console.WriteLine(second);
                break;
            }
            """);
    }

    [Theory]
    [InlineData("goto case 1;", false)]
    [InlineData("break;", true)]
    public async Task ReportsWithoutAFixWhenAJumpCanReuseACapturedVariable(string exit, bool isFixed)
    {
        var label = TestSpan.Create("case 1:");
        var test = SwitchSections()
            .WithSource(Switch($$"""
                {{label}}
                    int count = kind;
                    System.Action add = () => count++;
                    add();
                    break;
                default: { {{exit}} }
                """))
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, label);
        if (isFixed)
        {
            await test
                .Fix(SwitchSectionBracesAnalyzer.Rule).On(label)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
            return;
        }

        await test
            .ExpectNoFix(SwitchSectionBracesAnalyzer.Rule, label)
            .RunAsync();
    }

    [Theory]
    [InlineData("#if DEBUG\nreturn;\n#else\nbreak;\n#endif")]
    [InlineData("System.Console.WriteLine();\n#pragma warning disable CS0162\nbreak;")]
    [InlineData("{ }\n#if !DEBUG\nbreak;\n#endif")]
    public async Task ReportsWithoutAFixWhenStatementsHaveDirectives(string statements)
    {
        var label = TestSpan.Create("default:");
        await SwitchSections()
            .WithSource(Switch($"{label}\n{statements}"))
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, label)
            .ExpectNoFix(SwitchSectionBracesAnalyzer.Rule, label)
            .RunAsync();
    }

    [Fact]
    public async Task FixesSectionsInsideAConditionalRegion()
    {
        await FixesAll(
            """
            #if !NEVER
            case 1:
                return;
            #else
            case 2:
                return;
            #endif
            default:
                return;
            """,
            """
            #if !NEVER
            case 1:
            {
                return;
            }
            #else
            case 2:
                return;
            #endif
            default:
            {
                return;
            }
            """);
    }

    [Theory]
    [InlineData("CallerArgumentExpression(\"value\")", "string text = \"\"")]
    [InlineData("CallerLineNumber", "int line = 0")]
    public async Task ReportsWithoutAFixWhenACallObservesItsSource(string attribute, string parameter)
    {
        var label = TestSpan.Create("default:");
        var log = $"static void Log(int value, [System.Runtime.CompilerServices.{attribute}] {parameter}) {{ }}";
        await SwitchSections()
            .WithSource(Switch($"{label} Log(kind); break;", log))
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, label)
            .ExpectNoFix(SwitchSectionBracesAnalyzer.Rule, label)
            .RunAsync();
    }

    [Fact]
    public async Task FollowsTheConfiguredIndentation()
    {
        var outcome = await SwitchSections()
            .WithEditorConfig("root = true\n[*.cs]\ncsharp_indent_case_contents_when_block = true\n")
            .WithSource(Switch("default: return;"))
            .Fix(SwitchSectionBracesAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Equal(Switch("default:\n    {\n        return;\n    }"), outcome.Text);
    }

    private static async Task FixesAll(string sections, string expected)
    {
        var outcome = await SwitchSections()
            .WithSource(Switch(sections))
            .Fix(SwitchSectionBracesAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Equal(Switch(expected), outcome.Text);
    }

    private static CodeFixTestBuilder<SwitchSectionBracesAnalyzer, SwitchSectionBracesCodeFixProvider, DefaultVerifier> SwitchSections()
    {
        return Fixes.For<SwitchSectionBracesAnalyzer, SwitchSectionBracesCodeFixProvider>(Projects.Preview)
            .WithEditorConfig("root = true\n[*.cs]\ncsharp_indent_case_contents_when_block = false\n");
    }

    private static string Switch(string sections, string members = "")
    {
        return $$"""
            class C
            {
                {{members}}
                static void M(int kind)
                {
                    switch (kind)
                    {
            {{Indent(sections)}}
                    }
                }
            }
            """;
    }

    private static string Indent(string sections)
    {
        var lines = sections.Split('\n').Select(IndentLine);
        return string.Join("\n", lines);
    }

    private static string IndentLine(string line)
    {
        if (line.Length == 0)
        {
            return line;
        }

        if (line.StartsWith('#'))
        {
            return line;
        }

        return new string(' ', 12) + line;
    }
}
