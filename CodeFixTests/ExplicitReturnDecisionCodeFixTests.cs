using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ExplicitReturnDecisionCodeFixTests
{
    [Fact]
    public async Task ReturnsFoundValueBeforeNullableFallback()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Field(int index, string[] fields)
                    {
                        if (index < 0)
                        {
                            return null;
                        }

                        var value = fields[index].Trim();
                        return {{InterpolateDiagnostic("value.Length == 0 ? null : value", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    string? Field(int index, string[] fields)
                    {
                        if (index < 0)
                        {
                            return null;
                        }

                        var value = fields[index].Trim();
                        if (value.Length != 0)
                        {
                            return value;
                        }

                        return null;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task SplitsBooleanCallIntoTrueAndFalseReturns()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool IsUnsafe(string name)
                    {
                        if (name.Contains('/'))
                        {
                            return true;
                        }

                        return {{InterpolateDiagnostic("name.Contains(\"..\")", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    bool IsUnsafe(string name)
                    {
                        if (name.Contains('/'))
                        {
                            return true;
                        }

                        if (name.Contains(".."))
                        {
                            return true;
                        }

                        return false;
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task FixesReturnAfterGuardWithSideEffect()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool Check() => true;
                    void Log() { }

                    bool M(bool stop)
                    {
                        if (stop)
                        {
                            Log();
                            return false;
                        }

                        return {{InterpolateDiagnostic("Check()", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    bool Check() => true;
                    void Log() { }

                    bool M(bool stop)
                    {
                        if (stop)
                        {
                            Log();
                            return false;
                        }

                        if (Check())
                        {
                            return true;
                        }

                        return false;
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task EvaluatesCoalesceOperandOnlyOnce()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Read() => null;

                    string M(bool stop)
                    {
                        if (stop)
                        {
                            return "stop";
                        }

                        return {{InterpolateDiagnostic("Read() ?? \"fallback\"", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    string? Read() => null;

                    string M(bool stop)
                    {
                        if (stop)
                        {
                            return "stop";
                        }

                        var result = Read();
                        if (result is not null)
                        {
                            return result;
                        }

                        return "fallback";
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task ChoosesUnusedNameForNullableCallResult()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Read() => null;

                    string? M(bool stop)
                    {
                        var result = "previous";
                        if (stop)
                        {
                            return result;
                        }

                        return {{InterpolateDiagnostic("Read()", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    string? Read() => null;

                    string? M(bool stop)
                    {
                        var result = "previous";
                        if (stop)
                        {
                            return result;
                        }

                        var result1 = Read();
                        if (result1 is not null)
                        {
                            return result1;
                        }

                        return null;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task HandlesNullableValueCoalesce()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    int? Read() => null;

                    int M(bool stop)
                    {
                        if (stop)
                        {
                            return 0;
                        }

                        return {{InterpolateDiagnostic("Read() ?? 42", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    int? Read() => null;

                    int M(bool stop)
                    {
                        if (stop)
                        {
                            return 0;
                        }

                        var result = Read();
                        if (result.HasValue)
                        {
                            return result.Value;
                        }

                        return 42;
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task PreservesFloatingPointComparisonSemantics()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? M(double number, bool stop)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        return {{InterpolateDiagnostic("number > 0 ? null : \"found\"", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    string? M(double number, bool stop)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        if (!(number > 0))
                        {
                            return "found";
                        }

                        return null;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task DoesNotReplaceUserDefinedEqualityWithInequality()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? M(Odd left, Odd right, bool stop)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        return {{InterpolateDiagnostic("left == right ? null : \"found\"", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    string? M(Odd left, Odd right, bool stop)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        if (!(left == right))
                        {
                            return "found";
                        }

                        return null;
                    }
                    """,
                preamble: """
                    class Odd
                    {
                        public static bool operator ==(Odd? left, Odd? right) => true;
                        public static bool operator !=(Odd? left, Odd? right) => true;
                        public override bool Equals(object? value) => base.Equals(value);
                        public override int GetHashCode() => 0;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task KeepsCommentsAroundReturn()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool Check() => true;

                    bool M(bool stop)
                    {
                        if (stop)
                        {
                            return false;
                        }

                        // Check the remaining case.
                        return {{InterpolateDiagnostic("Check()", ExplicitReturnDecisionAnalyzer.Rule)}}; // End of decision.
                    }
                    """),
                after: """
                    bool Check() => true;

                    bool M(bool stop)
                    {
                        if (stop)
                        {
                            return false;
                        }

                        // Check the remaining case.
                        if (Check())
                        {
                            return true;
                        }

                        return false; // End of decision.
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task NegatesCallConditionWithoutParens()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool HasItems() => true;

                    string? Pick(bool stop)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        return {{InterpolateDiagnostic("HasItems() ? null : \"found\"", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    bool HasItems() => true;

                    string? Pick(bool stop)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        if (!HasItems())
                        {
                            return "found";
                        }

                        return null;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task NegatesMemberAccessConditionWithoutParens()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Pick(bool stop, Item item)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        return {{InterpolateDiagnostic("item.Valid ? null : item.Name", ExplicitReturnDecisionAnalyzer.Rule)}};
                    }
                    """),
                after: """
                    string? Pick(bool stop, Item item)
                    {
                        if (stop)
                        {
                            return null;
                        }

                        if (!item.Valid)
                        {
                            return item.Name;
                        }

                        return null;
                    }
                    """,
                preamble: """
                    class Item
                    {
                        public bool Valid { get; set; }
                        public string Name { get; set; } = "";
                    }
                    """)
            .RunAsync();
    }

    private static CodeFixTestBuilder<
        ExplicitReturnDecisionAnalyzer,
        ExplicitReturnDecisionCodeFixProvider,
        DefaultVerifier> Builder()
    {
        return Fixes.For<ExplicitReturnDecisionAnalyzer, ExplicitReturnDecisionCodeFixProvider>(Projects.CSharp12);
    }
}
