using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules.PackagedConsumers;

public sealed class PackagedFormattingTests
{
    private const string Fixture = "Formatting";

    private static readonly string[] ChangedFiles =
    [
        "Formatting.cs",
        "InitializerCalls.cs",
        "CallerInformation.cs",
        "ChoppedArguments.cs",
    ];

    // Their layout can't change without changing caller information or an async contract.
    private static readonly string[] Files =
    [
        .. ChangedFiles,
        "CallerExpressions.cs",
        "ChoppedArgumentObservers.cs",
        "TaskLike.cs",
    ];

    /// <summary>The global config of the package applies without any setup.</summary>
    [Fact]
    public Task EnablesRoslynatorRulesByDefault() =>
        CodingRulesPackage.Test()
            .WithSource("""
                public sealed class Consumer
                {
                    public int Value
                    {
                        get;
                        init;
                    }

                    public int Method() => System.Math.Abs(
                        -1);
                }
                """)
            .ExpectDiagnostic(RoslynatorIds.AccessorLayout)
            .ExpectDiagnostic(RoslynatorIds.BlockOrExpressionBody)
            .RunAsync();

    [Fact]
    public Task FormatsConsumer()
    {
        var test = CodingRulesPackage.Test()
            .InProject(CodingRulesPackage.CSharp12.WithNullable(NullableContextOptions.Disable))
            // dotnet format ignores the severities of a global config, so the documentation tells
            // consumers to copy this file.
            .WithEditorConfigFromPackage("config/CodingRules.Formatting.editorconfig")
            .WithSeverity(SealConcreteClassAnalyzer.Rule, ReportDiagnostic.Suppress);

        foreach (var file in Files)
        {
            test = test.WithSource(file, ConsumerFixture.Read(Fixture, file));
        }

        var formatted = test
            .ExpectDiagnosticCount(RoslynatorIds.AccessorLayout, 1)
            .ExpectDiagnosticCount(RoslynatorIds.BlockOrExpressionBody, 6)
            .ExpectDiagnosticCount(LeadingBooleanOperatorAnalyzer.Rule, 2)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.InitializerRule, 10)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ArgumentRule, 5)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, 5)
            .ExpectOutput("123345667890123\nnew CallerPayload(line: 0) { A = 1, B = 2 }\n18\n19\n27\n42")
            .Fix(
                RoslynatorIds.AccessorLayout,
                RoslynatorIds.BlockOrExpressionBody,
                LeadingBooleanOperatorAnalyzer.Rule.Id,
                InitializerCallLayoutAnalyzer.InitializerRule.Id,
                InitializerCallLayoutAnalyzer.ArgumentRule.Id,
                InitializerCallLayoutAnalyzer.ChoppedArgumentRule.Id)
            .WithWhitespaceFormatting();

        foreach (var file in ChangedFiles)
        {
            formatted = formatted.ExpectSource(
                file,
                ExpectedSource.Read(Path.GetFileNameWithoutExtension(file)));
        }

        // Fixing these would change what the called method sees.
        return formatted
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.InitializerRule, 2)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ArgumentRule, 1)
            .ExpectDiagnosticCount(InitializerCallLayoutAnalyzer.ChoppedArgumentRule, 2)
            .ExpectSameOutput()
            .RunAsync();
    }
}
