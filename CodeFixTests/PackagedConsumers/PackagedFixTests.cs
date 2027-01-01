using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules.PackagedConsumers;

/// <summary>A short example for each remaining family of fixes.</summary>
public sealed class PackagedFixTests
{
    [Fact]
    public Task UnchangedAssignment() =>
        FixesFile(UnchangedAssignmentAnalyzer.Rule, "UnchangedAssignment", findings: 6);

    [Fact]
    public Task StringConcatenation() =>
        FixesFile(StringConcatenationAnalyzer.Rule, "StringConcatenation", findings: 2);

    [Fact]
    public Task NamedArguments() =>
        CodingRulesPackage.Test()
            .WithOnlyRules(NamedArgumentAnalyzer.Rule)
            .WithOption(
                NamedArgumentAnalyzer.Rule,
                NamedArgumentSamples.AllowOption,
                NamedArgumentSamples.AllowedConstructor("Consumer"))
            .WithSource(ConsumerFixture.Read("NamedArguments", "Consumer.cs"))
            .ExpectDiagnosticCount(NamedArgumentAnalyzer.Rule, 4)
            .Fix(NamedArgumentAnalyzer.Rule)
            .ExpectSource(ExpectedSource.Read("NamedArguments"))
            .ExpectNoDiagnostics()
            .RunAsync();

    [Fact]
    public Task PositionalArgumentExceptions()
    {
        var unlisted = TestSpan.Create("(1, 2)");

        return CodingRulesPackage.Test()
            .WithAdditionalProject(
                "External",
                """
                namespace External;

                public static class Api
                {
                    public static bool Compare(int value, int limit) => value == limit;
                    public static bool Same(int value, int limit) => value == limit;
                    public static bool Other(int value, int limit) => value == limit;
                }
                """)
            .WithOnlyRules(NamedArgumentAnalyzer.Rule)
            .WithBuildProperty(
                "CodingRulesAllowPositionalArguments",
                "External::M:External.Api.Same(System.Int32,System.Int32)~System.Boolean")
            .WithSource($$"""
                [assembly: CodingRules.AllowExternalPositionalArguments(
                    assemblyName: "External",
                    declarationId: "M:External.Api.Compare(System.Int32,System.Int32)~System.Boolean")]

                public static class Consumer
                {
                    public static bool Run() =>
                        External.Api.Compare(1, 2)
                        && External.Api.Same(1, 2)
                        && External.Api.Other{{unlisted}};
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, unlisted)
            .RunAsync();
    }

    [Fact]
    public Task TrimmedLength() =>
        FixesSource(
            SpanTextAnalyzer.Rule,
            """
            public static class Consumer
            {
                public static int Run(string text) => text.Trim().Length;
            }
            """,
            """
            public static class Consumer
            {
                public static int Run(string text)
                {
                    static int InspectTextLength(string? sourceText)
                    {
                        var textLength = sourceText!.Length;
                        var textSpan = global::System.MemoryExtensions.AsSpan(text: sourceText, start: 0, length: textLength);
                        var trimmedText = global::System.MemoryExtensions.Trim(span: textSpan);
                        return trimmedText.Length;
                    }
                    return InspectTextLength(text);
                }
            }
            """);

    [Fact]
    public Task CombinedOperations() =>
        FixesSource(
            StatementOperationAnalyzer.CombinedRule,
            """
            public static class Consumer
            {
                public static int Compute(int first, int second, int third)
                {
                    return first++ + second + third;
                }
            }
            """,
            """
            public static class Consumer
            {
                public static int Compute(int first, int second, int third)
                {
                    int TODO_VARIABLE = first++;
                    int TODO_VARIABLE_1 = TODO_VARIABLE + second;
                    return TODO_VARIABLE_1 + third;
                }
            }
            """);

    [Fact]
    public Task ForwardedSentinel() =>
        FixesSource(
            PrimitiveSentinelAnalyzer.ForwardRule,
            """
            public static class Consumer
            {
                private static int Search(string text) => text.IndexOf('x');
                private static int Forward(string text) => Search(text);
                public static bool Run(string text) => Forward(text) >= 0;
            }
            """,
            """
            public static class Consumer
            {
                private static int Search(string text) => text.IndexOf('x');
                private static int Forward(string text)
                {
                    int sentinelResult = Search(text);
                    if (sentinelResult == -1)
                    {
                        return -1;
                    }
                    return sentinelResult;
                }
                public static bool Run(string text) => Forward(text) >= 0;
            }
            """);

    [Fact]
    public Task LongCondition() =>
        FixesSource(
            InlineConditionAnalyzer.ExcessRule,
            """
            public static class Consumer
            {
                public static bool Check(bool first, bool second, bool third, bool fourth)
                {
                    return first && second && third && fourth;
                }
            }
            """,
            """
            public static class Consumer
            {
                public static bool Check(bool first, bool second, bool third, bool fourth)
                {
                    bool TODO_CONDITION()
                    {
                        if (!first)
                        {
                            return false;
                        }
                        if (!second)
                        {
                            return false;
                        }
                        if (!third)
                        {
                            return false;
                        }
                        if (!fourth)
                        {
                            return false;
                        }
                        return true;
                    }
                    return TODO_CONDITION();
                }
            }
            """);

    [Fact]
    public Task ExplicitReturnDecision() =>
        FixesSource(
            ExplicitReturnDecisionAnalyzer.Rule,
            """
            public static class Consumer
            {
                public static bool Check(string value)
                {
                    if (value.Length == 0)
                    {
                        return false;
                    }

                    return value.Contains('x');
                }
            }
            """,
            """
            public static class Consumer
            {
                public static bool Check(string value)
                {
                    if (value.Length == 0)
                    {
                        return false;
                    }

                    if (value.Contains('x'))
                    {
                        return true;
                    }

                    return false;
                }
            }
            """);

    private static Task FixesFile(DiagnosticDescriptor rule, string name, int findings)
    {
        return CodingRulesPackage.Test()
            .WithOnlyRules(rule)
            .WithSource(ConsumerFixture.Read(name, "Consumer.cs"))
            .ExpectDiagnosticCount(rule, findings)
            .Fix(rule)
            .ExpectSource(ExpectedSource.Read(name))
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    private static Task FixesSource(DiagnosticDescriptor rule, string source, string fixedSource)
    {
        return CodingRulesPackage.Test()
            .WithOnlyRules(rule)
            .WithSource(source)
            .ExpectDiagnostic(rule)
            .Fix(rule)
            .ExpectSource(fixedSource)
            .ExpectNoDiagnostics()
            .RunAsync();
    }
}
