# Unsealed classes (CR1400)

Every class is sealed, abstract or static. Inheriting from a concrete class ties the subclass to its
implementation, and a virtual method that exists only for tests is a missing interface.

There is no fix: code outside the compilation may inherit from the class. Seal it, make it abstract,
or suppress the rule with the reason why a framework needs it open.

These are exempt:

- COM imports and BenchmarkDotNet benchmarks, which must stay open;
- an attribute whose generic variant only passes `typeof(T)` to it, as in
  `class FooAttribute<T>() : FooAttribute(typeof(T))`.
