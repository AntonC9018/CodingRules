# Named arguments (CR0500)

When several arguments of a call have the same type, all of them need names.
`Equals` methods and `string.Replace` are exempt.

## Names that say nothing

For methods, constructors and delegates of another assembly, CR0500 leaves arguments positional
when naming them would tell the reader nothing. That is so when the parameters it would report
for a type are all one of these:

- single letters, as in `math.dot(x, y)`, `Mathf.Max(a, b)`, `math.sincos(x, out s, out c)` and
  `new float3(x, y, z)`;
- one stem with numbers, as in `Math.Max(val1, val2)` and `Path.Combine(path1, path2)`. The number
  in a name such as `utf8` is part of its meaning when no other parameter has that stem;
- the operand pair `lhs, rhs` or `left, right`, in that order, as in `Vector3.Dot(lhs, rhs)`.

A single informative name is enough to report them all, as in
`Scale(float x, float y, float factor)` or `Frame(left, top, right, bottom)`. So are two kinds or
stems together, as in `Length(x1, y1, x2, y2)`.

A project that you reference counts as another assembly. In the same project, `x` and `y` are still
reported: rename the parameters or allow positional arguments.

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
