# CodingRules

Roslyn analyzers and code fixes for a set of C# coding standards.

The repository has the [coding standards][standards] and a [list of its rules][rules], where
"manual" means that there is no fix. The package also turns on [two Roslynator rules][formatting].
Open work is tracked in [GitHub issues][issues].

## Use

Add the package to a project:

```sh
dotnet add package Anton.CodingRules
```

Diagnostics are warnings by default. Change the severity in `.editorconfig`:

```ini
dotnet_diagnostic.CR0001.severity = error
```

A fix can reveal the next finding: a condition gets only one of CR0200 to CR0204 at a time, and an
operation only one of CR0300 to CR0302.

To apply fixes with `dotnet format`, first copy [these settings][formatting] into your
`.editorconfig`. Two rules have more options: [CR0500][named-arguments] and [CR1001][overloads].

## Build and test

Requires .NET 10 (see `global.json`). Restores `Anton.SourceGeneration.Sdk` from NuGet.org.

```sh
dotnet test CodingRules.slnx -c Release
dotnet pack Package/CodingRules.Package.csproj -c Release --output artifacts/local-feed
```

`pack` writes `Anton.CodingRules` to `artifacts/local-feed`, which `NuGet.Config` reads
as an optional local feed. For focused test runs, see [AGENTS.md](AGENTS.md).

For local SDK development against a SourceGenerators checkout, run
`./build/prepare-local-sdk.sh /path/to/SourceGenerators` first.

CI runs on every pull request and on pushes to `main`.

## Release

See [releases][releases].

## Agent guidance

The package ships agent guidance, which consumers must export explicitly; see
[consumer agent guidance][consumer-guidance]. A consuming example is in
`samples/AgentGuidance`.

[standards]: https://github.com/AntonC9018/CodingRules/blob/main/docs/coding-standards.md
[rules]: https://github.com/AntonC9018/CodingRules/blob/main/Analyzers/AnalyzerReleases.Unshipped.md
[issues]: https://github.com/AntonC9018/CodingRules/issues
[formatting]: https://github.com/AntonC9018/CodingRules/blob/main/docs/formatting.md
[overloads]: https://github.com/AntonC9018/CodingRules/blob/main/docs/overload-configuration.md
[named-arguments]: https://github.com/AntonC9018/CodingRules/blob/main/docs/named-arguments.md
[releases]: https://github.com/AntonC9018/CodingRules/blob/main/docs/releases.md
[consumer-guidance]: https://github.com/AntonC9018/CodingRules/blob/main/docs/consumer-agent-guidance.md
