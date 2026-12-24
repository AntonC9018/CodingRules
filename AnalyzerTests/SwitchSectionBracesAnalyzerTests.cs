using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class SwitchSectionBracesAnalyzerTests
{
    [Theory]
    [InlineData("Handle(); break;")]
    [InlineData("return;")]
    [InlineData("throw new System.Exception();")]
    [InlineData("goto default;")]
    [InlineData("{ Handle(); } break;")]
    [InlineData("{ Handle(); } { return; }")]
    [InlineData("if (kind == 1) { return; } else { return; }")]
    [InlineData("exit: { return; }")]
    public async Task ReportsStatementsOutsideOneBlock(string statements)
    {
        var label = TestSpan.Create("case 1:");
        await Analyzers.For<SwitchSectionBracesAnalyzer>()
            .WithSource(Switch($"{label} {statements}"))
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, label)
            .RunAsync();
    }

    [Theory]
    [InlineData("case 1: { Handle(); break; }")]
    [InlineData("case 1: { return; }")]
    [InlineData("case 1: case 2: { return; }")]
    public async Task AcceptsOneBlock(string section)
    {
        await Analyzers.For<SwitchSectionBracesAnalyzer>()
            .WithSource(Switch(section))
            .RunAsync();
    }

    [Fact]
    public async Task ReportsStackedLabelsOnceAtTheLastLabel()
    {
        var label = TestSpan.Create("case > 10 when kind != 12:");
        await Analyzers.For<SwitchSectionBracesAnalyzer>()
            .WithSource(Switch($"case 1: case 2: {label} return;"))
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, label)
            .RunAsync();
    }

    [Fact]
    public async Task ReportsDefaultAndNestedSections()
    {
        var outer = TestSpan.Create("case 1:");
        var inner = TestSpan.Create("case 2:");
        var fallback = TestSpan.Create("default:");
        await Analyzers.For<SwitchSectionBracesAnalyzer>()
            .WithSource($$"""
                class C
                {
                    static void M(int kind)
                    {
                        switch (kind)
                        {
                            {{outer}}
                                switch (kind)
                                {
                                    {{inner}}
                                        break;
                                }
                                break;
                            {{fallback}}
                                break;
                        }
                    }
                }
                """)
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, outer)
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, inner)
            .ExpectDiagnostic(SwitchSectionBracesAnalyzer.Rule, fallback)
            .RunAsync();
    }

    [Fact]
    public async Task AcceptsSwitchExpressions()
    {
        await Analyzers.For<SwitchSectionBracesAnalyzer>()
            .WithSource("class C { static int M(int kind) => kind switch { 1 => 2, _ => 3 }; }")
            .RunAsync();
    }

    private static string Switch(string section)
    {
        return $$"""
            class C
            {
                static void Handle() { }
                static void M(int kind)
                {
                    switch (kind)
                    {
                        {{section}}
                        default: { return; }
                    }
                }
            }
            """;
    }
}
