# Meziantou.Analyzer source reuse

`Analyzers/Sealing/SealConcreteClassAnalyzer.cs` adapts the candidate selection
and framework exclusions of [MA0053's ClassMustBeSealedAnalyzer.cs](https://github.com/meziantou/Meziantou.Analyzer/blob/decb1e62ae7205db62d8b6225220e108d05f52d4/src/Meziantou.Analyzer/Rules/ClassMustBeSealedAnalyzer.cs).
Pinned revision: `decb1e62ae7205db62d8b6225220e108d05f52d4`.
Copyright (c) Gérald Barré; MIT, reproduced in `LICENSE.txt`.

Changes: analyze hand-written source only; report public classes, exceptions, and classes with
virtual members or inheritors; check the COM import and benchmark exemptions by symbol; exempt
attributes with a forwarding generic variant.

No upstream binary, configuration or fixer is included.

The package includes this provenance and the MIT copyright/permission notice.
