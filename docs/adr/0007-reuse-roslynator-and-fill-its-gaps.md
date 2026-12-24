# Reuse Roslynator, and write our own rules for its gaps

Roslynator already has analyzers and fixes for part of our style, under a license that lets us ship
them. The package contains its unmodified binaries, so a consumer installs one package. We didn't
use a dependency because, by default, NuGet doesn't pass on the analyzers of a dependency.
We left out one of its fix libraries and wrote our own fix for RCS1016, because
[theirs can lose comments and returns](../../third-party/roslynator/README.md).

Only the rules we chose are on, because the others would bring in policies that nobody asked for.

Where its rules don't match what we want, we write our own. CR1100 reports `+` between strings,
because RCS1267 only covers `string.Concat`. CR0800 moves only `&&` and `||`, because RCS0027 also
moves arithmetic and other operators.
