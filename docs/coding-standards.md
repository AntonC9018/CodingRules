# Coding standards

They apply to all hand-written C#: production code, tests and generators. Also follow the
[agent guidance](agent-coding-rules.md) on duplication, parameter groups, builders, messages,
formulas, extracted conditions and comments.

## API design

- Break an API and update its callers, unless someone asked for compatibility.
- Name the arguments when a call has several of the same type and their order doesn't make their
  roles clear.
- Don't add a constructor overload only for dependency injection or tests. Change the constructor
  and its callers, or use a builder when several options are optional.
- Group more than three parameters of a contract that others implement or call: an interface or
  virtual method, a delegate, the constructor of an abstract class.
- Use a named record struct, not a tuple, in parameters, stored collections and method results. A
  local function may return a tuple.
- Show absence or failure in the return type. Only a private helper may return a sentinel such as
  `-1`, which its caller must check, or a signature a dependency imposes.
- Accept and return spans when the caller doesn't need to own the string and the lifetime allows it.
- Put what a failed operation knows into typed properties of a custom exception.

## Statements and conditions

- Do one conceptual operation per statement: calculate, convert, look up, validate, format and join
  before the call that uses the result. One argument per call may do simple work inline, such as
  `Assert.Empty(Directory.GetFiles(path))`, if the arguments inside it are plain values, arithmetic
  or lambdas.
- Join at most three simple operands with `&&` or `||`. Extract a longer condition, or one with side
  effects.
- Assign before the condition, not in it: `var c = Compare(a, b); if (c != 0)`.
- Return each outcome from its own `if` or `switch` branch, as a constant or variable: no ternary,
  no predicate after an early return, no Boolean variable set in the branches.
- Leave out `else` after a branch that returns or throws.

## Pipelines and lambdas

- Linear pipelines with simple lambdas are fine.
- Use a block lambda with named values for a projection that takes several steps, however long.
  Extract a local function only if its name or reuse helps the reader.
- Name a stage whose lambda contains another lambda. `Any`, `All` and `Where` may nest once.
- Pass both `keySelector:` and `elementSelector:` when you build a dictionary or lookup.
