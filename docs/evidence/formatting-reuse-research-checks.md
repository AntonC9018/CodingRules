# Formatting reuse research — source snapshots and experiments

> Historical run evidence, not current policy. Counts, hashes, timings and commit IDs are snapshots from the dates given. See the [evidence README](README.md).

Moved verbatim from the [formatting reuse research](../formatting-reuse-research.md) (research date 2026-10-15). The conclusions and recommendations stay in that document.

## Source snapshots

Source inspections use these snapshots, which are development snapshots unless a release is explicitly named:

| Project | Source snapshot | Downloaded NuGet version |
|---|---|---|
| Roslyn | `036431aef582b93345a8f54b7a452926d2abd459` | SDK formatter tested with .NET SDK **10.0.112** |
| Roslynator | `167f43468118e620c1a4637d83d227d0d638444d` | `Roslynator.Formatting.Analyzers` and `Roslynator.Analyzers` **5.0.1** |
| StyleCop | current `ea51bca2a9e8fa42a61920e3980398a0e3d87f82`; release `aeb5e0951d9449fe67d0da726691f70caba3bab2` | stable **1.1.118**, prerelease **1.3.79-beta** |
| Meziantou | `decb1e62ae7205db62d8b6225220e108d05f52d4` | `Meziantou.Analyzer` **3.0.303**, same repository commit in nuspec |
| CSharpier | source inspected at `f0d3353eaa6b2cc185de1728c2c275675ca23f1a` | `CSharpier` / `CSharpier.Core` **1.3.0**, nuspec commit `c3fe3f22a4f091eaf759e0b5aa8f3b9d3565e51b` |
| SourceGenerators SDK | `a0fbc38df472cdbebf694c3aff2c7c7562d0de40` | `Anton.SourceGeneration.Sdk` **1.1.0**, same repository commit in nuspec |


## Practical checks performed

Disposable `/tmp` fixtures only; source checkouts were not modified:

1. Downloaded/extracted all package versions listed above and inspected nuspecs, licenses, analyzer host directories, helper DLLs and code-fix DLLs.
2. Created a small `net10.0`, C# 12 project referencing the actual Roslynator formatting package. Enabled RCS0042/RCS0027/RCS0053 and `roslynator_binary_operator_new_line=before`; ran `dotnet format analyzers --diagnostics RCS0042 RCS0027 RCS0053 --no-restore`. It compacted `get; init;`, moved trailing `&&` (and `+`) to continuation starts, and preserved both sole-`new()` placements. This proves CLI discovery of these packaged fixes on that SDK, **not Visual Studio/Rider or Roslyn 4.10 compatibility**.
3. Ran `dotnet format style --diagnostics IDE0022 --no-restore` with `when_on_single_line:warning`. It converted `SimpleBlock` to `=> 3` and left existing multiline arrow expressions unchanged, confirming the source-level A12 gap.
4. Added Roslynator common package, enabled RCS1016 with both multiline options above, and ran `dotnet format analyzers --diagnostics RCS1016 --no-restore`. Both multiline arrows became return-bearing blocks; an existing simple arrow stayed intact.
5. Ran actual CSharpier 1.3.0 tool against multi-member initializers and a long arrow expression. It compacted the initializer and kept the multiline arrow, demonstrating policy mismatch rather than an untested assumption.

No JetBrains fixture run, IDE light-bulb run, Fix All stress test, packaged Anton integration or minimum-host run was performed. Source-level fix availability is not a claim that every consumer host discovers it.
