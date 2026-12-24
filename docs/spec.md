# Rules

The rules find what an analyzer can prove of the [coding standards](coding-standards.md).

All rules are warnings, skip generated code, and follow the usual `.editorconfig`, `#pragma` and
`SuppressMessage` settings. Most rules with a fix skip expression trees.

A fix is only offered where it keeps behavior: evaluation order, short-circuiting, comments, and
the values of caller-information parameters. Some findings of a fixable rule therefore have no fix.
When a fix has to invent a name, it uses `TODO_CONDITION`, `TODO_VARIABLE` or `TODO_CALCULATION`,
and CR1700 reports the name until you replace it.

| Rule | Reports | Fix |
| --- | --- | --- |
| CR0001 | A returned ternary, or another decision in the final return after an early return | Yes |
| CR0003 | A nested return of a ternary | Yes |
| CR0004 | A nested return of `??` | Yes |
| CR0005 | A nested return of a call that may return null | Yes |
| CR0006 | A nested return of a predicate | Yes |
| CR0200 | `&&` mixed with `\|\|` | Yes |
| CR0201 | Too many checks in one condition | Yes |
| CR0202 | Checks of unrelated values in one condition | Yes |
| CR0203 | A condition that also computes or changes a value | Yes |
| CR0204 | Three or more alternatives that differ in one constant | Yes |
| CR0205 | `else` after a branch that returns or throws | Yes |
| CR0206 | A multiline lambda in an `if` condition | No |
| CR0300 | Work nested in an argument | Yes |
| CR0301 | A ternary inside a larger expression | Yes |
| CR0302 | A change or a calculation inside a larger expression | Yes |
| CR0303 | A Boolean variable that every branch of the next `if` assigns | Yes |
| CR0400 | A projection that does several steps in one expression | Yes |
| CR0402 | A dictionary or lookup without explicit key and element selectors | Yes |
| CR0403 | A predicate lambda that combines checks with another one, or nests a third level | Yes |
| CR0404 | A lambda inside the expression body of a pipeline lambda | No |
| [CR0500](named-arguments.md) | Unnamed arguments of the same type | Yes |
| CR0600 | A non-private member that returns a sentinel | No |
| CR0601 | The unchecked sentinel of a private helper | Yes |
| CR0700 | A trimmed string that is only inspected | Yes |
| CR0701 | `Encoding.UTF8.GetBytes` of a literal | Yes |
| CR0800 | `&&` or `\|\|` at the end of a wrapped line | Yes |
| CR0801 | Object initializer members that share a line | Yes |
| CR0802 | A line break before the only constructor argument of a call | Yes |
| CR0803 | An embedded statement without braces | Yes |
| CR0804 | No space after a cast | Yes |
| CR0805 | A chain of calls on one line with more than two calls or 90 columns | Yes |
| CR0806 | The first argument of a wrapped list on the line of the call | Yes |
| [CR0900](tuple-data.md) | Tuples as data in results, parameters and collections | No |
| [CR1000](contract-parameters.md) | More than three parameters in a contract | No |
| [CR1001](overload-configuration.md) | Overloads that differ in one parameter type | No |
| CR1100 | `+` between strings | Yes |
| CR1200 | An assignment that may keep the old value | Yes |
| CR1300 | A timestamp formatted the same way twice | No |
| [CR1400](sealed-classes.md) | A concrete class that isn't sealed | No |
| CR1500 | Public non-generic collection members on a generic collection | No |
| CR1600 | Values that are only in the text of an exception | Yes |
| CR1700 | A `TODO_` name left by a fix | No |

The package also turns on RCS0042 and RCS1016 of Roslynator; see [formatting](formatting.md).

Not obvious from the table:

- A condition gets only one of CR0200 to CR0204, and an operation only one of CR0300 to CR0302.
  After its fix, the next one can appear.
- CR0600 hides CR0601 in the same member.
- CR0601 and CR0600 only know results of `IndexOf` and `LastIndexOf`, and loops that return an index
  or `-1`. Other sentinels are up to review.
- CR1100 exists because Roslynator's RCS1267 only covers `string.Concat`, not `+`.
- The fix of CR1600 changes the type of the exception, so there is no Fix All. Check what catches or
  serializes it.

## Open questions

Nothing reports these yet:

- Which strings with interpolated data need a structured message, and which are fine inline.
- Whether ordinary instance methods need parameter groups.
- Whether a purely local tuple, such as a swap, counts as data.
- Whether an exception should format its message on construction or when it's read.
