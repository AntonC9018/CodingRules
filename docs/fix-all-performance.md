# Statement-operation Fix All performance

Measurements, hashes, candidate details and wall-clock figures are snapshots
kept in the [Fix All performance evidence](evidence/fix-all-performance.md).

## Issue

Fix All for the statement-operation fixer reran the analyzer over the entire
project after every edit, then discarded diagnostics from other documents. Cost
grew with the number of unrelated documents. `InlineConditionFixAllProvider` had
the same project-wide scan.

## Decision

Both Fix All providers request semantic diagnostics for the current document
only. Each edit still replans against the updated compilation and retains the
existing saved-source checks for compiler diagnostics, call binding,
conversions and convergence. Sequential replanning semantics are unchanged.

## Verification approach

- A benchmark harness under `build/performance/FixAllBenchmark.csproj` runs
  against a directory containing the built analyzer and code-fix assemblies. It
  excludes Roslyn/JIT warm-up and asserts compilation, diagnostic convergence
  and unchanged unrelated documents. Its Roslyn references match the CLI host
  rather than adding another package dependency.

  ```sh
  dotnet run --project build/performance/FixAllBenchmark.csproj -c Release \
    -p:AnalyzerDirectory=/absolute/path/to/analyzers/dotnet/cs -- 256 12 20
  # Append `conditions` as the fourth argument for the condition fixer.
  ```

- Regression cases cover document/project/solution scopes with both actions and
  cross-file bindings for each provider. Existing interaction tests verify
  saved-source idempotence and replanning.
- Timing thresholds are deliberately excluded from unit tests because machine
  contention changes wall-clock results.

## Boundaries on the real-project cost

- Source hashes, rather than formatter messages, establish that an invocation
  left C# files unchanged: some hosts log files as formatted even when their
  final bytes are unchanged.
- Document-scoped reanalysis reduces work after each accepted edit. It does not
  remove workspace loading, initial analysis or the retained semantic checks.
- Routine formatting should use the consumer's project/path-scoped wrapper. The
  broad semantic cleanup is not intended to run on each compilation.
- One-file wrapper timings include tool restore and temporary-workspace setup,
  so they are not a measurement of analyzer execution alone.
- Completion passes ran over different source sets and are not a controlled
  speedup comparison.
