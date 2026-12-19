using System.Text.RegularExpressions;
using SourceGeneration.Testing.LocalNuGet;
using Xunit;

namespace CodingRules.PackagedConsumers;

/// <summary>
/// A consumer that enables only the rules under test. Its sources mark each expected finding with a
/// comment at the end of the line, such as <c>// CR0900: plan</c>, where <c>plan</c> is the text
/// that the finding starts at.
/// </summary>
internal sealed class PackagedConsumer(PackageConsumer consumer, string[] diagnosticIds)
{
    public const string PackageId = "Anton.CodingRules";

    private const string ProjectPath = "Consumer.csproj";
    private const string FindingsFile = "Findings.cs";

    private static readonly Regex MarkerComment = new(@"[ \t]*// C[RS]\d+: [^\r\n]*");

    private static readonly Regex Marker = new(@"(?<id>C[RS]\d+): (?<start>[^|]+)");

    public NuGetPackageFile Package => consumer.Packages[PackageId];

    public static Task AssertAsync(
        string fixture,
        string[] diagnosticIds,
        Func<PackagedConsumer, Task> verify)
    {
        return PreparePackageAsync(
            $"CodeFixTests/Consumers/{fixture}",
            prepared => verify(new PackagedConsumer(prepared, diagnosticIds)));
    }

    public static async Task PreparePackageAsync(
        string consumerPath,
        Func<PackageConsumer, Task> verify)
    {
        var tester = await LocalNuGetPackageTester.CreateAsync();
        var test = new PackageConsumptionTestBuilder(Path.GetFileName(consumerPath))
            .AddPackage("Package/CodingRules.Package.csproj")
            .AddProjectConsumer(consumerPath, builder => builder.Verify(verify))
            .Build();
        await tester.AssertAsync(test);
    }

    public string GetPath(string relativePath)
    {
        return consumer.GetPath(relativePath);
    }

    public string Read(string relativePath)
    {
        return File.ReadAllText(GetPath(relativePath));
    }

    public void Write(string relativePath, string content)
    {
        File.WriteAllText(GetPath(relativePath), content);
    }

    public void SetSeverity(string severity)
    {
        var rules = diagnosticIds.Select(id => $"dotnet_diagnostic.{id}.severity = {severity}");
        Write(
            ".editorconfig",
            $"""
            root = true

            [*.cs]
            dotnet_analyzer_diagnostic.severity = none
            dotnet_diagnostic.RCS0042.severity = none
            dotnet_diagnostic.RCS1016.severity = none
            {string.Join('\n', rules)}
            """);
    }

    public async Task<IReadOnlySet<SourceDiagnostic>> BuildAsync(
        int expectedExitCode = 0,
        params string[] options)
    {
        var build = await consumer.RunDotNetAsync(
            ["build", ProjectPath, "--no-incremental", .. options],
            expectedExitCode);
        return build.ParseDiagnostics();
    }

    /// <summary>Runs the program of the last successful build.</summary>
    public async Task<string> RunAsync()
    {
        var run = await consumer.RunDotNetAsync(["run", "--project", ProjectPath, "--no-build"]);
        return run.StandardOutput.ReplaceLineEndings("\n").TrimEnd();
    }

    public Task<DotNetCommandResult> FormatAnalyzersAsync(
        int expectedExitCode = 0,
        params string[] options)
    {
        return FormatAsync(
            "analyzers",
            expectedExitCode,
            ["--diagnostics", .. diagnosticIds, .. options]);
    }

    public Task<DotNetCommandResult> FormatAsync(
        string kind,
        int expectedExitCode = 0,
        params string[] options)
    {
        return consumer.RunDotNetAsync(
            ["format", kind, ProjectPath, "--no-restore", .. options],
            expectedExitCode);
    }

    /// <summary>
    /// Checks that the build reports exactly the marked findings, as the severity that
    /// .editorconfig or the command line asks for.
    /// </summary>
    public async Task AssertReportsMarkedFindingsAsync(int expectedCount)
    {
        var findings = FindMarkers(FindingsFile);
        var errors = AsErrors(findings);
        Assert.Equal(expectedCount, findings.Count);

        SetSeverity("none");
        Assert.Empty(await BuildAsync(expectedExitCode: 0, "-warnaserror"));

        SetSeverity("error");
        Assert.Equal(errors, await BuildAsync(expectedExitCode: 1));

        SetSeverity("warning");
        Assert.Equal(errors, await BuildAsync(expectedExitCode: 1, "-warnaserror"));

        // Last, because a failed build deletes the program that RunAsync needs.
        Assert.Equal(findings, await BuildAsync());
    }

    /// <summary>Checks that the compiler reports exactly the marked errors.</summary>
    public async Task AssertReportsMarkedErrorsAsync(string file)
    {
        var errors = AsErrors(FindMarkers(file));
        Assert.NotEmpty(errors);
        Assert.Equal(errors, await BuildAsync(expectedExitCode: 1));
    }

    /// <summary>
    /// Fixes until no finding is left. One dotnet format run applies one kind of fix per rule, so it
    /// can take several passes. Only the file with the findings may change, and once fixed it must
    /// stay the same.
    /// </summary>
    public async Task AssertFixesMarkedFindingsAsync(int maxPasses)
    {
        // A fix may move the comments with the code, so they would end up in the fixed source.
        Write(FindingsFile, MarkerComment.Replace(Read(FindingsFile), ""));
        var original = ReadSources();

        var pass = 0;
        do
        {
            pass++;
            Assert.True(pass <= maxPasses, $"Findings are left after {maxPasses} passes.");

            var previous = Read(FindingsFile);
            await FormatAnalyzersAsync();
            Assert.NotEqual(previous, Read(FindingsFile));
        }
        while ((await BuildAsync()).Count != 0);

        Assert.Empty(await BuildAsync(expectedExitCode: 0, "-warnaserror"));

        var changedFiles = ReadSources()
            .Except(original)
            .Select(source => source.Key);
        Assert.Equal([FindingsFile], changedFiles);

        await AssertFormatChangesNothingAsync();
        await FormatAnalyzersAsync(expectedExitCode: 0, "--verify-no-changes");
    }

    public async Task AssertFormatChangesNothingAsync()
    {
        var sources = ReadSources();
        await FormatAnalyzersAsync();
        Assert.Equal(sources, ReadSources());
    }

    public SortedDictionary<string, string> ReadSources()
    {
        var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(consumer.Directory, "*.cs"))
        {
            sources.Add(Path.GetFileName(path), File.ReadAllText(path));
        }

        return sources;
    }

    private static HashSet<SourceDiagnostic> AsErrors(IEnumerable<SourceDiagnostic> findings)
    {
        return findings
            .Select(finding => finding with { IsError = true })
            .ToHashSet();
    }

    private HashSet<SourceDiagnostic> FindMarkers(string file)
    {
        var findings = new HashSet<SourceDiagnostic>();
        var lines = File.ReadAllLines(GetPath(file));
        for (var i = 0; i < lines.Length; i++)
        {
            var comment = MarkerComment.Match(lines[i]);
            if (!comment.Success)
            {
                continue;
            }

            var code = lines[i][..comment.Index];
            foreach (Match marker in Marker.Matches(comment.Value))
            {
                var start = marker.Groups["start"].Value.Trim();
                var index = code.IndexOf(start, StringComparison.Ordinal);
                Assert.True(index >= 0, $"{file} has no '{start}' on line {i + 1}.");
                findings.Add(new SourceDiagnostic(
                    file,
                    Line: i + 1,
                    Column: index + 1,
                    IsError: false,
                    marker.Groups["id"].Value));
            }
        }

        return findings;
    }
}
