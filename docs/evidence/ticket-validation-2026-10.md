# Ticket validation runs, 2026-10

> Historical run evidence, not current policy. Counts, hashes, timings and commit IDs are snapshots from the dates given. See the [evidence README](README.md).

Validation and verification sections moved verbatim from the
[ScheduleLib follow-up tickets](../tickets/schedulelib-follow-up/README.md) and
[string concatenation](../string-concatenation.md). The implementation issues and
decisions that these runs exposed stay in the ticket and rule documents.

## Ticket 05 — Verification (2026-10-18)

All commands completed successfully in the current worktree:

```sh
dotnet test CodingRules.slnx -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903
dotnet test AnalyzerTests/CodingRules.Analyzers.Tests.csproj -c Release --filter FullyQualifiedName~ContractParameterAnalyzerTests -p:WarningsNotAsErrors=NU1902%3BNU1903
python3 -m unittest discover -s build/tests -v
dotnet pack Package/CodingRules.Package.csproj -c Release --output artifacts/contract-parameters
python3 build/verify-contract-consumer.py artifacts/contract-parameters
python3 build/verify-tuple-consumer.py artifacts/contract-parameters
git diff --check
```

The full suite passed 96 analyzer and 922 code-fix tests (1,018 total); the
focused suite passed all 32 CR1000 tests. Python passed all 15 checks. Pack
produced `Anton.CodingRules.0.1.0.nupkg`; the consumer gates passed nine CR1000
and six CR0900 exact findings with their accepted/generated and configuration
checks. The final focused rerun also verifies the fixture anchor parsing after
making it insensitive to CRLF line endings. Whitespace checks passed.

`%3B` is MSBuild's escaped semicolon. The existing transitive
System.Security.Cryptography.Pkcs 9.0.6 NU1902/NU1903 advisories remained visible
under the requested command-scoped warning exception; no repository-wide audit
suppression was introduced. No rule-policy decision remains blocked.

## Ticket 11 — Validation

Focused: 43 passed. Broad: 161 analyzer tests and 1,032 code-fix tests passed,
with zero failures. `%3B` passes the existing semicolon-separated NU1902/NU1903
warning overrides through MSBuild's command-line parser. The broad exclusion
also omits package/consumer-named fixture tests, beyond the heavyweight class.

Cycle 4 review regression: expanding an earlier arrow method changed a later
`observer?[0]` indexer's implicit caller line from 5 to 13. Both source-observer
scanning and saved-source binding validation now include conditional indexers.
The regression verifies analyzer/direct-fixer rejection of the implicit caller
line and preserved null/non-null behavior for explicit positional/named caller
lines and ordinary optional defaults. Focused: 57 passed. Broad: 161 analyzer
tests and 1,052 code-fix tests passed, with zero failures; all package/packaged/
consumer tests were excluded. No pack or consumer gates ran.

```sh
dotnet test CodeFixTests/CodingRules.CodeFixes.Tests.csproj -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903 --filter 'FullyQualifiedName~UnchangedAssignmentTests&FullyQualifiedName!~Package&FullyQualifiedName!~Packaged&FullyQualifiedName!~Consumer' --no-restore
dotnet test CodingRules.slnx -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903 --filter 'FullyQualifiedName!~PackageConsumptionTests&FullyQualifiedName!~Packaged&FullyQualifiedName!~Package&FullyQualifiedName!~Consumer'
```

## Ticket 12 — Validation

Focused: 36 passed. Broad: 197 analyzer tests and 1,052 code-fix tests passed,
with zero failures. `%3B` transports the existing NU1902/NU1903 warning overrides
through MSBuild's property parser. All Package/Packaged/Consumer-named tests are
excluded. The new Python gate passed a syntax-only parse; no pack or consumer
gate was executed.

```sh
dotnet test AnalyzerTests/CodingRules.Analyzers.Tests.csproj -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903 --filter 'FullyQualifiedName~RepeatedFormattingAnalyzerTests&FullyQualifiedName!~Package&FullyQualifiedName!~Packaged&FullyQualifiedName!~Consumer'
dotnet test CodingRules.slnx -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903 --filter 'FullyQualifiedName!~PackageConsumptionTests&FullyQualifiedName!~Package&FullyQualifiedName!~Packaged&FullyQualifiedName!~Consumer'
```

## Ticket 13 — Validation (2026-10-18)

- Focused sealing tests: **45 passed**. The resumed WIP initially passed 42/43;
  selecting a generated first partial declaration hid the hand-written finding.
  Declaration actions with symbol deduplication fix that case. Class/record
  declaration order and inherited external benchmark constraints are covered.
- Broad solution tests: **242 analyzer + 1,052 code-fix tests passed**, zero
  failures. Both runs exclude Package, Packaged and Consumer test names; the
  broad run also explicitly excludes PackageConsumptionTests.
- Both runs use Release and the command-scoped
  `-p:WarningsNotAsErrors=NU1902%3BNU1903` exception for existing transitive
  dependency advisories. No repository warning policy changed.
- No pack or consumer gate ran. The final stable candidate must still run
  `build/verify-sealed-classes-consumer.py` with the shared candidate archive.

## Ticket 14 — Validation (2026-10-18)

- Focused `AgentGuidanceExportTests`: **5 passed**. They stage the declared package
  assets and invoke the real MSBuild target without packing/restoring a consumer.
  Coverage includes normal build, missing destination, paths with spaces,
  re-export, existing instructions and sample read-directive resolution.
- Broad solution: **247 analyzer + 1,052 code-fix tests passed**, zero failures.
  Focused and broad filters exclude Package, Packaged and Consumer names; the
  broad run explicitly excludes PackageConsumptionTests as well. Both use
  Release and `-p:WarningsNotAsErrors=NU1902%3BNU1903` for existing advisories.
- `git diff --check` and Python syntax validation of the new deferred gate passed.
- No pack or consumer gate ran. Final stable-package verification must run
  `build/verify-agent-guidance-consumer.py` with the shared candidate archive.
  The gate requires an existing package, isolates the sample feed/cache, checks
  archived versus exported bytes and preserves unrelated instructions. It does
  not prove any particular agent obeys the read directive. CI remains disabled.

## Review Cycle 3 verification — 2026-10-18 (tickets 05, 06, 08)

Verified source: `0f5c2da82faf31cec8f0e47972ecc292a59b89e3` on
`feat/schedulelib-follow-up`, using .NET SDK 10.0.112.

### Commands and results

These commands ran sequentially, with builds enabled so the checks used the
current source:

```sh
dotnet test AnalyzerTests/CodingRules.Analyzers.Tests.csproj -c Release \
  -p:WarningsNotAsErrors=NU1902%3BNU1903 \
  --filter 'FullyQualifiedName~ContractParameterAnalyzerTests|FullyQualifiedName~OverloadConfigurationAnalyzerTests' \
  --logger 'trx;LogFileName=cycle3-analyzers.trx' \
  --results-directory /tmp/codingrules-cycle3-verification
# Passed: 38 CR1000 + 57 CR1001 tests; 0 failed or skipped.

dotnet test CodingRules.slnx -c Release \
  -p:WarningsNotAsErrors=NU1902%3BNU1903 \
  --filter 'FullyQualifiedName~ReviewedCompound' \
  --logger 'trx;LogFilePrefix=cycle3-compound' \
  --results-directory /tmp/codingrules-cycle3-verification
# Passed: 4 analyzer + 30 code-fix/runtime tests; 0 failed or skipped.

dotnet test CodingRules.slnx -c Release \
  -p:WarningsNotAsErrors=NU1902%3BNU1903 \
  --filter 'FullyQualifiedName!~PackageConsumptionTests' \
  --logger 'trx;LogFilePrefix=cycle3-broad' \
  --results-directory /tmp/codingrules-cycle3-verification
# Passed: 163 analyzer + 946 code-fix tests (1,109 total); 0 failed or skipped.

git diff --check
# Passed.
```

The existing NU1902/NU1903 advisories for transitive
`System.Security.Cryptography.Pkcs` 9.0.6 remained visible under the documented
command-scoped warning overrides. No audit configuration changed.

No `dotnet pack`, `PackageConsumptionTests`, or `build/verify-*-consumer.py`
gate ran in this pass, following AGENTS.md and the test-latency report. The
package-fixture and gate changes in the accepted fixes still require the single
final candidate run after all tickets are done. PR #34 remains open and draft;
CI remains disabled. Ticket 09 was not started.

## Ticket 10 — string concatenation local validation

Local validation on 2026-10-18 passed 42 focused tests, followed sequentially
by 161 analyzer and 990 code-fix tests in the broad check (1,151 total):

```sh
dotnet test CodeFixTests/CodingRules.CodeFixes.Tests.csproj -c Release '-p:WarningsNotAsErrors=NU1902%3BNU1903' --filter 'FullyQualifiedName~CodingRules.StringConcatenationTests&FullyQualifiedName!~PackageConsumptionTests&FullyQualifiedName!~Packaged&FullyQualifiedName!~Consumer' --logger 'console;verbosity=minimal'
dotnet test CodingRules.slnx -c Release '-p:WarningsNotAsErrors=NU1902%3BNU1903' --filter 'FullyQualifiedName!~PackageConsumptionTests&FullyQualifiedName!~Packaged&FullyQualifiedName!~Consumer' --logger 'console;verbosity=minimal'
```

Both filters explicitly exclude PackageConsumptionTests and every name
containing Packaged or Consumer. The existing transitive NU1902/NU1903 audit
warnings use the command-scoped override specified by the repository policy.
