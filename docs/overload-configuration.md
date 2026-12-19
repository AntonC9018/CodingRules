# Overloads that need a builder (CR1001)

When a method has several parameters and an overload differs in the type of one of them, the
overloads multiply with every new option. Replace them with a builder that has a method per option.

Methods with a single parameter may have overloads, such as `Parse(string)` and
`Parse(ReadOnlySpan<char>)`. So may `Equals` on an equality comparer.

A builder itself is exempt. It is recognized by a name ending in `Builder`, `Descriptor` or
`Configurator`, or by `[CodingRules.ConfigurationBuilder]`.
To use other endings, list all of them, separated by commas:

```xml
<CodingRulesBuilderSuffixes>Builder,Descriptor,Configurator,Options</CodingRulesBuilderSuffixes>
```

There is no fix, because the new API and its callers need a design.
