using SourceGeneration.Testing.LocalNuGet;
using Xunit;

namespace CodingRules.PackagedConsumers;

public sealed class PackageContentTests
{
    private const string AnalyzerDirectory = "analyzers/dotnet/cs/";

    [Fact]
    public Task IncludesItsAnalyzersAndRoslynatorWithLicenses() =>
        VerifyAsync(
            consumer =>
            {
                var package = consumer.Packages[CodingRulesPackage.Id];
                Assert.Equal("MIT AND Apache-2.0", package.LicenseExpression);
                Assert.Superset(
                    new HashSet<string>
                    {
                        AnalyzerDirectory + "CodingRules.Analyzers.dll",
                        AnalyzerDirectory + "CodingRules.CodeFixes.dll",
                        AnalyzerDirectory + "CodingRules.Shared.dll",
                        "third-party/roslynator/LICENSE.txt",
                        "third-party/roslynator/NOTICE.md",
                        "third-party/roslynator/APACHE-2.0.txt",
                        "third-party/roslynator/README.md",
                        AnalyzerDirectory + "Roslynator.Formatting.Analyzers.CodeFixes.dll",
                    },
                    package.Entries.ToHashSet());

                // Its fix of RCS1016 is unsafe, so the package has its own.
                Assert.DoesNotContain(
                    AnalyzerDirectory + "Roslynator.CSharp.Analyzers.CodeFixes.dll",
                    package.Entries);
                return Task.CompletedTask;
            });

    // AgentGuidanceExportTests covers the options of the export.
    [Fact]
    public Task ExportsAgentGuidanceOfInstalledPackage() =>
        VerifyAsync(
            async consumer =>
            {
                const string file = "agent-coding-rules.md";
                var directory = consumer.GetPath("guidance");

                await consumer.RunDotNetAsync(
                    [
                        "msbuild",
                        "-restore",
                        "-t:ExportCodingRulesAgentGuidance",
                        $"-p:CodingRulesAgentGuidanceDirectory={directory}",
                    ]);

                Assert.Equal(
                    consumer.Packages[CodingRulesPackage.Id].ReadEntry("agent-guidance/" + file),
                    File.ReadAllBytes(Path.Combine(directory, file)));
            });

    private static async Task VerifyAsync(Func<PackageConsumer, Task> verify)
    {
        var tester = await LocalNuGetPackageTester.CreateAsync();
        var test = new PackageConsumptionTestBuilder("AgentGuidance")
            .AddPackage(CodingRulesPackage.Project)
            .AddProjectConsumer("samples/AgentGuidance", consumer => consumer.Verify(verify))
            .Build();
        await tester.AssertAsync(test);
    }
}
