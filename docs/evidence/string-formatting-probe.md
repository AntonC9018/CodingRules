# String-formatting CR03 probe

> Historical run evidence, not current policy. Counts, hashes, timings and commit IDs are snapshots from the dates given. See the [evidence README](README.md).

Moved verbatim from the [string-formatting examples research](../string-formatting-examples-research.md).

Original header lines: "ScheduleLib source is pinned to `4c26748e448fe7ccbdffc3f8f6c4b05ffddce144`;
CR03 was inspected and probed from CodingRules `70ae752`."

The temporary console harness used SDK 10.0.112, Roslyn 4.10, C# 12, and the
existing built StatementOperationAnalyzer. It compiled isolated shapes with
real expressions and reduced surrounding types/signatures; E4 also included
the actual ListStringBuilder implementation. These are CR03 observations, not
a full ScheduleLib analysis, complete real-project overload proof, or tested
refactorings. Other diagnostic families were not run.
