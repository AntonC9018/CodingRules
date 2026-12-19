# Named arguments (CR0500)

When several arguments of a call have the same type, all of them need names.
`Equals` methods and framework calls with a well-known order, such as `Math.Min`, `string.Replace`
and `Path.Combine`, are exempt.

## Allow positional arguments

For your own method, constructor or local function, use the attribute:

```csharp
[CodingRules.AllowPositionalArguments]
static int Subtract(int left, int right) => left - right;

[method: CodingRules.AllowPositionalArguments]
record struct Point(int X, int Y);
```

For a method of another assembly, register its
[documentation ID](https://learn.microsoft.com/dotnet/csharp/language-reference/xmldoc/#id-strings):

```csharp
[assembly: CodingRules.AllowExternalPositionalArguments(
    assemblyName: "External",
    declarationId: "M:External.Api.Compare(System.Int32,System.Int32)~System.Boolean")]
```

Several projects can share a list of `Assembly::ID` entries separated by `|`.
Set it in one of these, and the first one found is used:

1. `dotnet_code_quality.CR0500.allow_positional_arguments` in `.editorconfig`;
2. the same option in a `.globalconfig`;
3. the MSBuild property `CodingRulesAllowPositionalArguments`.

In a list, write `%`, `#`, `;` and `|` inside an ID as `%25`, `%23`, `%3B` and `%7C`.
An entry that doesn't match exactly one method is ignored without a message.
