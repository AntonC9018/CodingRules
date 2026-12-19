using System.Text.RegularExpressions;
using SourceGeneration.Testing.LocalNuGet;
using Xunit;

namespace CodingRules.PackagedConsumers;

public sealed class PackageContentTests
{
    private const string SamplePath = "samples/AgentGuidance";

    private static readonly Regex ReadDirective = new("Read and follow `(?<path>[^`]+)`");

    [Fact]
    public Task IncludesRoslynatorWithItsLicenses() =>
        PackagedConsumer.PreparePackageAsync(
            SamplePath,
            consumer =>
            {
                const string analyzers = "analyzers/dotnet/cs/";
                var package = consumer.Packages[PackagedConsumer.PackageId];
                Assert.Equal("MIT AND Apache-2.0", package.LicenseExpression);
                Assert.Superset(
                    new HashSet<string>
                    {
                        "third-party/roslynator/LICENSE.txt",
                        "third-party/roslynator/NOTICE.md",
                        "third-party/roslynator/APACHE-2.0.txt",
                        "third-party/roslynator/README.md",
                        "buildTransitive/Anton.CodingRules.props",
                        "config/CodingRules.globalconfig",
                        analyzers + "Roslynator.Formatting.Analyzers.CodeFixes.dll",
                    },
                    package.Entries.ToHashSet());
                Assert.DoesNotContain(
                    analyzers + "Roslynator.CSharp.Analyzers.CodeFixes.dll",
                    package.Entries);
                Assert.Equal(
                    15,
                    package.Entries.Count(entry =>
                        entry.StartsWith(analyzers + "Roslynator", StringComparison.Ordinal)
                        && entry.EndsWith(".dll", StringComparison.Ordinal)));
                return Task.CompletedTask;
            });

    [Fact]
    public Task ExportsAgentGuidanceOnlyOnRequest() =>
        PackagedConsumer.PreparePackageAsync(SamplePath, AssertExportsAgentGuidanceAsync);

    private static async Task AssertExportsAgentGuidanceAsync(PackageConsumer consumer)
    {
        var package = consumer.Packages[PackagedConsumer.PackageId];
        var rules = package.ReadEntry("agent-guidance/agent-coding-rules.md");
        Assert.NotEmpty(package.ReadEntry("agent-guidance/consumer-agent-guidance.md"));

        var instructionsPath = consumer.GetPath("AGENTS.md");
        var instructions = File.ReadAllText(instructionsPath);
        var exportedPath = consumer.GetPath(
            ReadDirective.Match(instructions).Groups["path"].Value);
        var exportDirectory = Path.GetDirectoryName(exportedPath)!;

        await consumer.RunDotNetAsync(["build"]);
        Assert.False(File.Exists(exportedPath));

        var failedExport = await ExportAsync(consumer, directory: null, expectedExitCode: 1);
        Assert.Contains(
            "Set CodingRulesAgentGuidanceDirectory",
            failedExport.StandardOutput);

        await ExportAsync(consumer, exportDirectory);
        Assert.Equal(rules, File.ReadAllBytes(exportedPath));

        // Exporting again replaces the exported file and nothing else.
        const string otherInstructions = "Preserve directory-specific instructions.\n";
        var otherInstructionsPath = Path.Combine(exportDirectory, "AGENTS.md");
        File.WriteAllText(otherInstructionsPath, otherInstructions);
        File.WriteAllText(exportedPath, "A local edit to the generated guidance.\n");
        await ExportAsync(consumer, exportDirectory);
        Assert.Equal(rules, File.ReadAllBytes(exportedPath));
        Assert.Equal(otherInstructions, File.ReadAllText(otherInstructionsPath));
        Assert.Equal(instructions, File.ReadAllText(instructionsPath));

        var directoryWithSpace = consumer.GetPath("exported guidance");
        await ExportAsync(consumer, directoryWithSpace);
        Assert.Equal(
            rules,
            File.ReadAllBytes(Path.Combine(directoryWithSpace, Path.GetFileName(exportedPath))));
    }

    private static Task<DotNetCommandResult> ExportAsync(
        PackageConsumer consumer,
        string? directory,
        int expectedExitCode = 0)
    {
        string[] destination = directory is null
            ? []
            : [$"-p:CodingRulesAgentGuidanceDirectory={directory}"];
        return consumer.RunDotNetAsync(
            ["msbuild", "-t:ExportCodingRulesAgentGuidance", .. destination],
            expectedExitCode);
    }
}
