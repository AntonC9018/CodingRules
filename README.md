# CodingRules

Roslyn analyzers and code fixes for the C# coding standards in
[FindJobHelper's `AGENTS.md`](https://github.com/AntonC9018/FindJobHelper/blob/0f579ef650d0f06c7bb04ff7c32b8daf97b65986/AGENTS.md).

The complete rule set is in [docs/spec.md](docs/spec.md). Open work is tracked in
[GitHub issues](https://github.com/AntonC9018/CodingRules/issues).

Diagnostics are warnings by default. Consumers can change severity in `.editorconfig`:

```ini
dotnet_diagnostic.CR0001.severity = error
```

## Build and test

Requires .NET 10 (see `global.json`). Restores `Anton.SourceGeneration.Sdk` from NuGet.org.

```sh
dotnet test CodingRules.slnx -c Release
dotnet pack Package/CodingRules.Package.csproj -c Release --output artifacts/local-feed
```

The package is `Anton.CodingRules`. `pack` writes it to `artifacts/local-feed`, which
`NuGet.Config` reads as an optional local feed.

For local SDK development against a SourceGenerators checkout, run
`./build/prepare-local-sdk.sh /path/to/SourceGenerators` first.

CI runs on every pull request and on pushes to `main`.

## Release

1. Bump `Version` in `Package/CodingRules.Package.csproj` and merge after main CI passes.
2. Publish a GitHub release tagged `v<Version>` on a commit that passed main CI.

A tag push alone publishes nothing. `release.yml` publishes the package retained by that
CI run to NuGet. One-time NuGet trusted publishing setup is in
[docs/releases.md](docs/releases.md).

## Agent guidance

The package ships agent guidance, which consumers must export explicitly; see
[docs/consumer-agent-guidance.md](docs/consumer-agent-guidance.md). A consuming example is in
`samples/AgentGuidance`.
