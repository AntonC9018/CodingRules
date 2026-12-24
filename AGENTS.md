# CodingRules contributor guidance

- Before writing or reviewing C#, read [docs/coding-standards.md](docs/coding-standards.md) and
  [docs/agent-coding-rules.md](docs/agent-coding-rules.md), which also ships to consumers.
- Before changing a rule or its fix, read [docs/spec.md](docs/spec.md). Report conservatively: every
  pattern has a fix test, and CR0001 reports only what it can fix.
- Use the terms of [CONTEXT.md](CONTEXT.md).
- Record a decision and its reason in `docs/adr/` when the code can't show it. History, test results
  and plans belong in Git, pull requests and issues.

## Testing

- While developing, run only the tests of the code you changed, with `--filter`. Don't run
  `dotnet pack` or the package tests: they are slow.
- When the change is done, run these one after the other, never at the same time:
  1. `dotnet test CodingRules.slnx -c Release --filter FullyQualifiedName!~Package`
  2. `dotnet test CodingRules.slnx -c Release --filter FullyQualifiedName~Package`, which packs the
     project itself unless `PACKAGE_TESTING_DIRECTORY` holds a packed `.nupkg`.
