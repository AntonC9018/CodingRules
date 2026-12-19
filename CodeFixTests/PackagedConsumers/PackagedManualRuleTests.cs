using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules.PackagedConsumers;

/// <summary>Rules without a code fix.</summary>
public sealed class PackagedManualRuleTests
{
    // The compiler reports this for a type that does not exist.
    private const string UnknownTypeError = "CS0246";

    [Fact]
    public Task TupleData() =>
        ReportsWithoutFix(
            TupleDataAnalyzer.Rule,
            TupleDataSamples.Findings,
            TupleDataSamples.Accepted,
            generated: "class Generated { public (int, int) Result() { return (1, 2); } }");

    [Fact]
    public Task ContractParameters() =>
        ReportsWithoutFix(
            ContractParameterAnalyzer.Rule,
            ContractParameterSamples.Findings,
            ContractParameterSamples.Accepted,
            generated: "interface IGenerated { void Execute(int first, int second, int third, int fourth); }");

    [Fact]
    public Task OverloadConfiguration() =>
        ReportsWithoutFix(
            OverloadConfigurationAnalyzer.Rule,
            OverloadConfigurationSamples.Findings,
            OverloadConfigurationSamples.Accepted,
            generated: """
                class Generated
                {
                    public static void Save(object input, System.IO.Stream output) { }
                    public static void Save(object input, string path) { }
                }
                """);

    [Fact]
    public Task RepeatedFormatting() =>
        ReportsWithoutFix(
            RepeatedFormattingAnalyzer.Rule,
            RepeatedFormattingSamples.Findings,
            RepeatedFormattingSamples.Accepted,
            generated: """
                using static System.Globalization.CultureInfo;
                class Generated
                {
                    void Format(System.DateTime start, System.DateTime end)
                    {
                        _ = start.ToString("o", InvariantCulture);
                        _ = end.ToString("o", InvariantCulture);
                    }
                }
                """);

    [Fact]
    public Task SealedClasses() =>
        ReportsWithoutFix(
            SealConcreteClassAnalyzer.Rule,
            SealedClassSamples.Findings,
            SealedClassSamples.Accepted,
            generated: "class Generated { }");

    [Fact]
    public Task ReportsOnlyCompilerErrorsForUnresolvedContract()
    {
        var missing = TestSpan.Create("Missing");

        return CodingRulesPackage.Test()
            .WithOnlyRules(ContractParameterAnalyzer.Rule)
            .WithSource($"interface IUnresolved {{ void Execute({missing} input, int b, int c, int d); }}")
            .ExpectDiagnostic(UnknownTypeError, missing, DiagnosticSeverity.Error)
            .RunAsync();
    }

    [Fact]
    public Task ReadsBuilderSuffixesOfProject()
    {
        const string suffixes = "CodingRulesBuilderSuffixes";
        const string builders = """
            public class WidgetBuilder
            {
                public void Configure(int input, int value) { }
                public void Configure(int input, string value) { }
            }

            public class WidgetSetup
            {
                public void Configure(int input, int value) { }
                public void Configure(int input, string value) { }
            }
            """;

        return CodingRulesPackage.Test()
            .WithOnlyRules(OverloadConfigurationAnalyzer.Rule)
            .WithBuildProperty(suffixes, "Builder,Setup")
            .WithSource(builders)
            .RunAsync();
    }

    [Fact]
    public Task ExemptsDefaultAndMarkedBuilders() =>
        CodingRulesPackage.Test()
            .WithOnlyRules(OverloadConfigurationAnalyzer.Rule)
            .WithSource(TestCode.Create($$"""
                public class WidgetDescriptor
                {
                    public void Configure(int input, int value) { }
                    public void Configure(int input, string value) { }
                }

                [CodingRules.ConfigurationBuilder]
                public class Marked
                {
                    public void Configure(int input, int value) { }
                    public void Configure(int input, string value) { }
                }

                public class WidgetSetup
                {
                    public void {{InterpolateDiagnostic("Configure", OverloadConfigurationAnalyzer.Rule)}}(int input, int value) { }
                    public void {{InterpolateDiagnostic("Configure", OverloadConfigurationAnalyzer.Rule)}}(int input, string value) { }
                }
                """))
            .RunAsync();

    /// <summary>The compiler of the unit tests doesn't know extension blocks, but the SDK's does.</summary>
    [Fact]
    public Task FindsBuilderInReceiverOfExtensionBlock() =>
        CodingRulesPackage.Test()
            .InProject(ConsumerProject.Default.WithLanguageVersion(LanguageVersion.Preview))
            .WithOnlyRules(OverloadConfigurationAnalyzer.Rule)
            .WithSource(TestCode.Create($$"""
                public class WidgetBuilder { }

                public class Context { }

                public static class Extensions
                {
                    extension (WidgetBuilder builder)
                    {
                        public void Apply(int input, int value) { }
                        public void Apply(int input, string value) { }
                    }

                    extension (Context context)
                    {
                        public void Single(int value) { }
                        public void Single(string value) { }
                        public void {{InterpolateDiagnostic("Pair", OverloadConfigurationAnalyzer.Rule)}}(int input, int value) { }
                        public void {{InterpolateDiagnostic("Pair", OverloadConfigurationAnalyzer.Rule)}}(int input, string value) { }
                    }
                }
                """))
            .RunAsync();

    private static Task ReportsWithoutFix(
        DiagnosticDescriptor rule,
        TestCode findings,
        string accepted,
        string generated)
    {
        return CodingRulesPackage.Test()
            .WithBuildProperty("AllowUnsafeBlocks", "true")
            .WithOnlyRules(rule)
            .WithSource(findings)
            .WithSource("Accepted.cs", accepted)
            .WithSource("Generated.g.cs", generated)
            .ExpectConfigurableSeverity()
            .ExpectNoFix(rule)
            .RunAsync();
    }
}
