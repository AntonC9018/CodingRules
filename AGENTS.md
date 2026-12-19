# CodingRules contributor guidance

- Follow the coding standards in [docs/spec.md](docs/spec.md).
- Use the terms of [CONTEXT.md](CONTEXT.md).
- Record a decision and its reason in `docs/adr/` when the code can't show it. Don't write down
  history, test results or plans; those belong in Git, pull requests and issues.
- Report conservatively. CR0001 reports only what it can fix, and every pattern has a fix test.
- Follow [docs/agent-coding-rules.md](docs/agent-coding-rules.md) when you act on a duplication
  finding or design a builder.

## Testing

- Run the focused tests for the code you changed first (targeted `--filter`).
- For a broad local check, exclude the heavyweight package tests:
  `dotnet test CodingRules.slnx -c Release --filter FullyQualifiedName!~PackageConsumptionTests`.
- Do not run `dotnet pack` or the `build/verify-*-consumer.py` gates while
  developing. `PackageConsumptionTests` and those gates each repack the package
  and spawn consumer builds/formatters, so they dominate implementation time.
  Run them once at the end, against a single stable candidate package, and in
  CI. The gates accept an explicit package path so one candidate can be reused.
- Avoid running heavy validation (solution tests, package tests, consumer
  gates) concurrently on this machine; scheduler, CPU, memory, and disk
  contention have caused multi-minute timeouts. The full suite must end green.
