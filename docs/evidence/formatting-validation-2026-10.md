# Packaged formatting and SDK dependency validation, 2026-10

> Historical run evidence, not current policy. Counts, hashes, timings and commit IDs are snapshots from the dates given. See the [evidence README](README.md).

Moved verbatim from [packaged formatting](../formatting.md) and
[analyzer dependencies](../sdk-dependencies.md). The current formatting
behaviour and gate contract are described in those documents.

## Slice 02/03 validation, 2026-10-16

Validation on 2026-10-16: all **951** solution tests passed (41 analyzer and
910 code-fix tests, including **66** focused formatting cases). Commands:

```sh
dotnet test CodingRules.slnx -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903
dotnet test CodeFixTests/CodingRules.CodeFixes.Tests.csproj -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903 --filter FullyQualifiedName~FormattingReuseTests
python3 -m unittest discover -s build/tests -v
dotnet pack Package/CodingRules.Package.csproj -c Release --output /tmp/codingrules-ticket03-20261016
python3 build/verify-formatting-consumer.py /tmp/codingrules-ticket03-20261016
git diff --check
```

The focused formatting run, all **15** Python build guard tests, standalone
Release pack and isolated consumer gate also passed. The archive at
`/tmp/codingrules-ticket03-20261016/Anton.CodingRules.0.1.0.nupkg` was checked
directly; all 15 retained upstream DLLs matched the pinned NuGet assets byte
for byte. The gate confirmed exact output, two unchanged custom async bodies,
all six retained arrow comments, a byte-identical second fixing pass, successful
whitespace verification and a final compiler build with zero warnings/errors.
Its expected analyzer-verification exit 2 contained only the eight protected
manual cases described above; the A1-only check returned exit 0. `git diff
--check` also passed.

## Slice 02 negative control

In slice 02, temporarily bypassing the suppressor with the original upstream provider made
all six arrow-comment exact-output regressions fail and reproduced CS0161 for
the custom task-like method. The temporary negative-control changes were
restored before the passing runs; both custom method/local-function diagnostics
are also tested directly against the guarded provider without a suppressor.

## A1 caller-information safety validation, 2026-10-18

Validation on 2026-10-18 (A1 caller-information safety): the baseline at
`f6e2310` was reproduced in a scratch copy under
`/tmp/codingrules-a1-caller-repro`. All ten isolated runtime regressions failed
before the fix, covering individual actions and exported Fix All for enclosing
expression captures, constructor line numbers and downstream line numbers in a
later member. A freshly packed baseline also changed the constructor value from
18 to 17, changed the captured compact initializer to multiline text, and moved
the downstream value from 27 to 30. These observations used compiler-emitted
runtime values after formatting and reparsing, not token equality alone.

The corrected implementation passed **986** solution tests (64 analyzer and
922 code-fix tests), including **78** focused formatting cases, and all **15**
Python build tests. Verification commands:

```sh
dotnet test CodingRules.slnx -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903
dotnet test CodeFixTests/CodingRules.CodeFixes.Tests.csproj -c Release -p:WarningsNotAsErrors=NU1902%3BNU1903 --filter FullyQualifiedName~FormattingReuseTests
python3 -m unittest discover -s build/tests -v
dotnet pack Package/CodingRules.Package.csproj -c Release --output /tmp/codingrules-a1-caller-package
python3 build/verify-formatting-consumer.py /tmp/codingrules-a1-caller-package
git diff --check
```

The isolated gate passed exact source, runtime output and byte-identical second
passes. The A1-only check returned the expected exit 2 for exactly three retained
manual warnings; the combined check contained those three plus the existing
eight RCS1016 manual cases. The final compiler build passed with only the three
explicitly permitted and asserted A1 warnings. All 15 bundled Roslynator DLLs
matched the pinned 5.0.1 NuGet assets byte for byte. No third-party code was copied
or modified; existing MIT/Apache-2.0 licensing and provenance remain accurate.
The command-scoped NU1902/NU1903 exception still covers the pre-existing Pkcs
9.0.6 test-dependency advisories only.

## Original test dependency baseline, 2026-10-15

All 885 tests passed: 41 analyzer and 844 code-fix tests, including packaged
consumer checks. This is test-coverage evidence, not a successful default
restore. Dependency repair belongs in the shared testing graph rather than
adding a permanent audit exception to each consumer.
