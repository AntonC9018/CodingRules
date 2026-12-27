# Contracts with many parameters (CR1000)

An interface method, virtual or abstract method, delegate, or constructor of an abstract class may
have up to three parameters, plus a trailing `CancellationToken`. Others implement or call such a
contract, so every added parameter changes all of them. Ordinary non-virtual methods and
constructors of concrete types aren't reported.

Put values that belong together into one type, and use it in every layer that passes them on.
There is no fix, because only you know which values belong together.

Implementations of a contract from another assembly are exempt. If a delegate has to match such a
member, name that member:

```csharp
[CodingRules.ExternalSignature(typeof(ISpanFormattable), nameof(ISpanFormattable.TryFormat))]
delegate bool TryFormat(
    Span<char> destination, out int written, ReadOnlySpan<char> format, IFormatProvider? provider);
```
