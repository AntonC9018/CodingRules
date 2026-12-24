using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules.PackagedConsumers;

public sealed class PackagedFixableRuleTests
{
    private const string RunSample = "System.Console.WriteLine(C.Run());";

    [Fact]
    public Task StatementOperations()
    {
        DiagnosticDescriptor[] rules =
        [
            StatementOperationAnalyzer.NestedRule,
            StatementOperationAnalyzer.ConditionalRule,
            StatementOperationAnalyzer.CombinedRule,
            InlineConditionAnalyzer.OperationsRule,
        ];

        return CodingRulesPackage.Test()
            .WithOnlyRules(rules)
            .WithSource(StatementOperationSamples.Findings)
            .WithSource("Accepted.cs", StatementOperationSamples.Accepted)
            .WithSource("Program.cs", RunSample)
            .WithSource(
                "Generated.g.cs",
                """
                using System.Linq;
                static class Generated {
                    static int[] Path(bool flag, int[] parts) => flag
                        ? new[] { 1 }.Concat(parts).ToArray() : new[] { 2 }.Concat(parts).ToArray();
                    static bool Has(System.IServiceProvider provider, System.Type type) => provider.GetService(type) is null;
                }
                """)
            .ExpectConfigurableSeverity()
            .ExpectOutput("True;6:1;paths;section;defaults/key:profiles/user/key;True:False")
            .Fix(rules)
            .ExpectSource(ExpectedSource.Read("StatementOperations"))
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public Task InlineConditions()
    {
        DiagnosticDescriptor[] rules =
        [
            InlineConditionAnalyzer.MixedRule,
            InlineConditionAnalyzer.ExcessRule,
            InlineConditionAnalyzer.IndependentRule,
            InlineConditionAnalyzer.OperationsRule,
            InlineConditionAnalyzer.AlternativesRule,
        ];

        return CodingRulesPackage.Test()
            .WithOnlyRules(rules)
            .WithSource(InlineConditionSamples.Findings)
            .WithSource("Accepted.cs", InlineConditionSamples.Accepted)
            .WithSource("Program.cs", RunSample)
            .WithSource(
                "Generated.g.cs",
                """
                class Generated {
                    void Apply() {
                        try { throw new GoogleApiException(400); }
                        catch (GoogleApiException e) when ((int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422) { }
                    }
                }
                """)
            .ExpectConfigurableSeverity()
            .Fix(rules)
            .ExpectSource(ExpectedSource.Read("InlineConditions"))
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public Task CompoundPredicates() =>
        CodingRulesPackage.Test()
            .WithOnlyRules(CompoundPredicateAnalyzer.Rule)
            .WithSource(CompoundPredicateSamples.Findings)
            .WithSource("Accepted.cs", CompoundPredicateSamples.Accepted)
            .WithSource("Runtime.cs", CompoundPredicateSamples.Runtime)
            .WithSource("Program.cs", RunSample)
            .WithSource(
                "Generated.g.cs",
                """
                using System.Linq;
                static class Generated {
                    static bool Compound(int[] ids) => ids.Any(id => id > 0 && ids.Any(p => p == id));
                    static bool Deep(int[] ids) => ids.Any(a => ids.Any(b => ids.Any(c => c == a)));
                }
                """)
            .ExpectConfigurableSeverity()
            .ExpectOutput("lab0|lab1|lab2|True|True|True|False|True|True|True|True")
            .Fix(CompoundPredicateAnalyzer.Rule)
            .ExpectSource(ExpectedSource.Read("CompoundPredicates"))
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

    [Fact]
    public Task DecisionValues() =>
        CodingRulesPackage.Test()
            .WithOnlyRules(DecisionValueAnalyzer.Rule)
            .WithSource(TestCode.Create($$"""
                public static class Findings
                {
                    public static bool First(bool flag)
                    {
                        bool {{InterpolateDiagnostic("value", DecisionValueAnalyzer.Rule)}};
                        if (flag) { value = true; } else { value = false; }
                        return value;
                    }

                    public static bool Nested(bool first, bool second)
                    {
                        bool {{InterpolateDiagnostic("result", DecisionValueAnalyzer.Rule)}};
                        if (first) { result = true; }
                        else { if (second) { result = false; } else { result = first; } }
                        return result;
                    }
                }
                """))
            .WithSource(
                "Accepted.cs",
                """
                public static class Accepted
                {
                    public static bool Initialized(bool flag)
                    {
                        bool value = false;
                        if (flag) { value = true; }
                        return value;
                    }

                    public static bool Partial(bool flag)
                    {
                        bool value;
                        if (flag) { value = true; } else { return false; }
                        return value;
                    }
                }
                """)
            .WithSource(
                "Generated.g.cs",
                """
                public static class Generated {
                    public static bool M(bool flag) {
                        bool result;
                        if (flag) { result = true; } else { result = false; }
                        return result;
                    }
                }
                """)
            .ExpectConfigurableSeverity()
            .Fix(DecisionValueAnalyzer.Rule)
            .ExpectSource(ExpectedSource.Read("DecisionValues"))
            .ExpectNoDiagnostics()
            .RunAsync();

    [Fact]
    public Task LayoutRules()
    {
        DiagnosticDescriptor[] rules =
        [
            EarlyReturnLayoutAnalyzer.Rule,
            InitializerCallLayoutAnalyzer.InitializerRule,
            BracesAndCastSpacingAnalyzer.BracesRule,
            BracesAndCastSpacingAnalyzer.CastRule,
            FluentChainLayoutAnalyzer.Rule,
            SwitchSectionBracesAnalyzer.Rule,
        ];

        return CodingRulesPackage.Test()
            .WithOnlyRules(rules)
            .WithSource("""
                using System.Linq;

                public sealed record Frame(int State);

                public static class Consumer
                {
                    public static int Cast(long pid)
                    {
                        if (pid > 0)
                            return (int)pid;
                        return 0;
                    }

                    public static bool Branch(bool value)
                    {
                        if (value)
                        {
                            return true;
                        }
                        else
                        {
                            return false;
                        }
                    }

                    public static int[] Chain(int[] values) => values.Where(value => value > 0).Select(value => value).ToArray();
                    public static int[] Short(int[] values) => values.Skip(1).ToArray();
                    public static Frame Update(Frame frame) => frame with { State = 1 };

                    public static int Select(int kind)
                    {
                        switch (kind)
                        {
                            case 1:
                                return 2;
                            default:
                                return 3;
                        }
                    }
                }
                """)
            .ExpectDiagnostic(EarlyReturnLayoutAnalyzer.Rule)
            .ExpectDiagnostic(InitializerCallLayoutAnalyzer.InitializerRule)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.BracesRule)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.CastRule)
            .ExpectDiagnosticCount(FluentChainLayoutAnalyzer.Rule, 2)
            .ExpectDiagnosticCount(SwitchSectionBracesAnalyzer.Rule, 2)
            .Fix(rules)
            .ExpectSource(ExpectedSource.Read("LayoutRules"))
            .ExpectNoDiagnostics()
            .RunAsync();
    }
}
