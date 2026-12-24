# Coding standards

The standards apply to all hand-written C#: production code, tests and generators.
The analyzers find what they can prove. The rest is up to the author and the reviewer.

## API design

- Break an API and update its callers, unless someone asked for compatibility.
- Name the arguments when a call has several of the same type and their order doesn't make their
  roles clear.
- Don't add a constructor overload only for dependency injection or tests. Change the constructor
  and its callers, or use a builder when several options are optional.
- Group more than three parameters of a contract that others implement or call: an interface or
  virtual method, a delegate, the constructor of an abstract class.
- Use a builder when a method has more than one parameter and overloads for one of them.
- Use a named record struct instead of a tuple in parameters, stored collections and the results of
  methods. A local function may return a tuple.
- Show absence or failure in the return type. Only a private helper may return a sentinel such
  as `-1`, and its caller must check it. Signatures imposed by a dependency are exempt.
- Accept and return spans when the caller doesn't need to own the string and the lifetime allows it.
- Put what a failed operation knows into typed properties of a custom exception.

## Statements and conditions

- Do one conceptual operation per statement. Calculate, convert, look up, validate, format and join
  before the call that uses the result.
- One argument per call may do simple work inline: a call, a chain of calls, an interpolation or a
  construction. The arguments inside it must be plain values, arithmetic or lambdas. So
  `Assert.Empty(Directory.GetFiles(path))` is fine.
- Keep a cohesive formula whole, inside a method or property that names it. `a[j - 1]` is element
  access, not a calculation.
- Join at most three simple operands with `&&` or `||`. Put a longer condition, or one with side
  effects, into a local function with one guard clause per check, defined before its use.
- Don't set a Boolean variable in the branches of a decision. Return from each branch.
- Assign before the condition, not in it: `var c = Compare(a, b); if (c != 0)`.
- Return each outcome from its own `if` or `switch` branch. Returning a constant or a variable
  is fine; a ternary is not, and neither is a predicate after an early return.
- Leave out `else` after a branch that returns or throws.

## Pipelines and lambdas

- Linear pipelines with simple lambdas are fine.
- Use a block lambda with named values for a projection that takes several steps. It may be as long
  as it needs to be; extract a local function only if its name or reuse helps the reader.
- Name a stage whose lambda contains another lambda. `Any`, `All` and `Where` may nest once.
- Name the key and value selectors when you build a dictionary or lookup.

## Duplication

Code that looks the same may mean different things. Follow the
[agent guidance](agent-coding-rules.md#review-duplication-by-meaning) before you merge it.
