# CodingRules

Roslyn analyzers and code fixes for the C# coding standards in
[FindJobHelper's `AGENTS.md`][standards].

The complete rule set is in [the spec][spec]. Open work is tracked in
[GitHub issues][issues].

## Use

Add the package to a project:

```sh
dotnet add package Anton.CodingRules
```

Diagnostics are warnings by default. Change the severity in `.editorconfig`:

```ini
dotnet_diagnostic.CR0001.severity = error
```

The fixer workflow with `dotnet format` needs the packaged formatting snippet
described in [packaged formatting][formatting]. Two MSBuild properties tune rules:
`CodingRulesBuilderSuffixes` is described in [overload configuration][overloads], and
`CodingRulesAllowPositionalArguments` in [named arguments][named-arguments].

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

1. Bump `Version` in `Package/CodingRules.Package.csproj` and merge after main CI passes.
2. Publish a GitHub release tagged `v<Version>` on a commit that passed main CI.

A tag push alone publishes nothing. `release.yml` publishes the package retained by that
CI run to NuGet. One-time NuGet trusted publishing setup is in [release setup][releases].

## Agent guidance

The package ships agent guidance, which consumers must export explicitly; see
[consumer agent guidance][consumer-guidance]. A consuming example is in
`samples/AgentGuidance`.

[standards]: https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/AGENTS.md
[spec]: https://github.com/AntonC9018/CodingRules/blob/main/docs/spec.md
[issues]: https://github.com/AntonC9018/CodingRules/issues
[formatting]: https://github.com/AntonC9018/CodingRules/blob/main/docs/formatting.md
[overloads]: https://github.com/AntonC9018/CodingRules/blob/main/docs/overload-configuration.md
[named-arguments]: https://github.com/AntonC9018/CodingRules/blob/main/docs/named-arguments.md
[releases]: https://github.com/AntonC9018/CodingRules/blob/main/docs/releases.md
[consumer-guidance]: https://github.com/AntonC9018/CodingRules/blob/main/docs/consumer-agent-guidance.md
