using System.Threading.Tasks;
using SourceGeneration.Testing.LocalNuGet;
using Xunit;

namespace CodingRules;

public sealed class PackageConsumptionTests
{
    [Theory]
    [InlineData("UnchangedAssignment", DiagnosticIds.UnchangedAssignment)]
    [InlineData("StringConcatenation", DiagnosticIds.StringConcatenation)]
    [InlineData("Spans", DiagnosticIds.TransientTextInspection)]
    [InlineData("Sentinels", DiagnosticIds.UncheckedHelperSentinel)]
    [InlineData("NamedArguments", DiagnosticIds.NamedArgumentRoles)]
    [InlineData("InlineCondition", DiagnosticIds.ExcessConditionChecks)]
    [InlineData("ExplicitReturnDecision", DiagnosticIds.ExplicitReturnDecision)]
    public Task AppliesPackagedFix(string consumer, string diagnosticId) =>
        AssertPackagedFixes($"AppliesPackaged{consumer}Fix", (consumer, diagnosticId));

    [Fact]
    public Task AppliesPackagedStatementOperationFixes() =>
        AssertPackagedFixes(
            nameof(AppliesPackagedStatementOperationFixes),
            ("StatementOperation0300", DiagnosticIds.NestedArgumentOperation),
            ("StatementOperation0301", DiagnosticIds.UnnamedConditionalValue),
            ("StatementOperation0302", DiagnosticIds.CombinedStatementOperations));

    private static async Task AssertPackagedFixes(
        string testName,
        params (string Consumer, string DiagnosticId)[] cases)
    {
        var tester = await LocalNuGetPackageTester.CreateAsync();
        var builder = new PackageConsumptionTestBuilder(testName)
            .AddPackage("Package/CodingRules.Package.csproj");

        foreach (var (consumer, diagnosticId) in cases)
        {
            builder = builder.AddProjectConsumer(
                $"CodeFixTests/Consumers/{consumer}",
                c => c.ExpectCodeFix(
                    diagnosticId,
                    "Consumer.cs",
                    $"CodeFixTests/Expected/{consumer}.Fixed.cs.txt"));
        }

        await tester.AssertAsync(builder.Build());
    }
}
