# Formatting

The package contains [Roslynator's](../third-party/roslynator/README.md) analyzers and turns on two
of them: RCS0042, which keeps accessors such as `get; init;` on one line, and RCS1016, which turns a
multiline expression body into a block. All other Roslynator rules are off.

The package configures the rules with a global configuration, and your `.editorconfig` overrides it.

`dotnet format` ignores the severities in a global configuration. Before you use it, copy
`config/CodingRules.Formatting.editorconfig` from the package into your `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.RCS0042.severity = warning
dotnet_diagnostic.RCS1016.severity = warning
dotnet_diagnostic.CR0806.severity = warning
csharp_preserve_single_line_blocks = true
csharp_new_line_before_members_in_object_initializers = true
csharp_indent_case_contents_when_block = false
```

`csharp_preserve_single_line_blocks = false` contradicts RCS0042: the formatter would undo its fix.

`csharp_indent_case_contents_when_block = false` lines up the braces of a `switch` section with its
label. C# formatters indent them by default.
