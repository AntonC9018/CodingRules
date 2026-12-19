using System.Text;
using SourceGeneration.Testing.LocalNuGet;
using Xunit;

namespace CodingRules.PackagedConsumers;

public sealed class PackagedFormattingTests
{
    private const string Fixture = "Formatting";

    // The file with the custom async contracts has no expected version, because it must not change.
    private const string UnchangedFile = "TaskLike.cs";

    private static readonly Dictionary<string, string> ExpectedFiles = new()
    {
        ["Consumer.cs"] = "Formatting",
        ["InitializerCalls.cs"] = "InitializerCalls",
        ["CallerInformation.cs"] = "CallerInformation",
        ["CallerExpressions.cs"] = "CallerExpressions",
        ["ChoppedArguments.cs"] = "ChoppedArguments",
        ["ChoppedArgumentObservers.cs"] = "ChoppedArgumentObservers",
    };

    // Fixing these would change what the called method sees, so they stay as warnings.
    private static readonly HashSet<SourceDiagnostic> CallerFindings =
    [
        new("CallerExpressions.cs", 9, 62, IsError: false, "CR0801"),
        new("CallerInformation.cs", 17, 12, IsError: false, "CR0802"),
        new("CallerInformation.cs", 19, 31, IsError: false, "CR0801"),
        new("ChoppedArgumentObservers.cs", 11, 23, IsError: false, "CR0806"),
        new("ChoppedArgumentObservers.cs", 13, 37, IsError: false, "CR0806"),
    ];

    [Fact]
    public Task FormatsConsumer() =>
        PackagedConsumer.AssertAsync(
            Fixture,
            ["RCS0042", "RCS1016", "CR0800", "CR0801", "CR0802", "CR0806"],
            async consumer =>
            {
                await AssertFindingsAsync(consumer);
                var behavior = await consumer.RunAsync();
                Assert.Equal(
                    "123345667890123\nnew CallerPayload(line: 0) { A = 1, B = 2 }\n18\n19\n27\n42",
                    behavior);

                // The analyzer filter of dotnet format ignores severities from a global config, so
                // the documentation tells consumers to copy this file.
                var template = consumer.Package.ReadEntry(
                    "config/CodingRules.Formatting.editorconfig");
                consumer.Write(
                    ".editorconfig",
                    "root = true\n\n" + Encoding.UTF8.GetString(template));

                var expected = ReadExpectedSources(consumer);
                await consumer.FormatAnalyzersAsync();
                await consumer.FormatAsync("whitespace");
                Assert.Equal(expected, consumer.ReadSources());

                await AssertOnlyCallerFindingsAreLeftAsync(consumer, expected);

                await consumer.FormatAnalyzersAsync();
                await consumer.FormatAsync(
                    "whitespace",
                    expectedExitCode: 0,
                    "--verify-no-changes");
                Assert.Equal(expected, consumer.ReadSources());

                Assert.Equal(
                    CallerFindings,
                    await consumer.BuildAsync(
                        expectedExitCode: 0,
                        "-warnaserror",
                        "-p:WarningsNotAsErrors=CR0801%3BCR0802%3BCR0806"));
                Assert.Equal(behavior, await consumer.RunAsync());
            });

    private static async Task AssertFindingsAsync(PackagedConsumer consumer)
    {
        var findings = await consumer.BuildAsync();
        var counts = findings
            .GroupBy(finding => finding.Id)
            .ToDictionary(group => group.Key, group => group.Count());
        var expectedCounts = new Dictionary<string, int>
        {
            ["RCS0042"] = 1,
            ["RCS1016"] = 6,
            ["CR0800"] = 2,
            ["CR0801"] = 10,
            ["CR0802"] = 5,
            ["CR0806"] = 5,
        };
        Assert.Equal(expectedCounts, counts);
    }

    private static async Task AssertOnlyCallerFindingsAreLeftAsync(
        PackagedConsumer consumer,
        IReadOnlyDictionary<string, string> sources)
    {
        const int changesNeeded = 2;
        var callerCheck = await consumer.FormatAsync(
            "analyzers",
            changesNeeded,
            "--diagnostics",
            "CR0801",
            "CR0802",
            "CR0806",
            "--verify-no-changes");
        Assert.Equal(CallerFindings, callerCheck.ParseDiagnostics());

        // dotnet format ignores suppressors. Whether it also reports a finding without a fix depends
        // on the SDK version.
        var suppressedFindings = FindSuppressedFindings(sources);
        Assert.Equal(8, suppressedFindings.Count);
        var fullCheck = await consumer.FormatAnalyzersAsync(
            changesNeeded,
            "--verify-no-changes");
        var left = fullCheck.ParseDiagnostics();
        Assert.Superset(CallerFindings, left.ToHashSet());
        Assert.Subset(
            CallerFindings.Union(suppressedFindings).ToHashSet(),
            left.ToHashSet());
    }

    private static List<SourceDiagnostic> FindSuppressedFindings(
        IReadOnlyDictionary<string, string> sources)
    {
        string[] markers = ["=> /* preserve", "=> // preserve", "async MyTask<int>"];
        var findings = new List<SourceDiagnostic>();
        foreach (var file in new[] { "Consumer.cs", UnchangedFile })
        {
            var lines = sources[file].Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (markers.Any(lines[i].Contains))
                {
                    findings.Add(new SourceDiagnostic(
                        file,
                        Line: i + 1,
                        Column: lines[i].IndexOf("=>", StringComparison.Ordinal) + 1,
                        IsError: false,
                        "RCS1016"));
                }
            }
        }

        return findings;
    }

    private static SortedDictionary<string, string> ReadExpectedSources(PackagedConsumer consumer)
    {
        var sources = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [UnchangedFile] = consumer.Read(UnchangedFile),
        };
        foreach (var (file, expectedName) in ExpectedFiles)
        {
            // The project copies the Expected folder next to the tests.
            sources.Add(
                file,
                File.ReadAllText(Path.Combine(
                    AppContext.BaseDirectory,
                    "Expected",
                    expectedName + ".Fixed.cs.txt")));
        }

        return sources;
    }
}
