# Configure an operation with several forms through a builder

An operation with more than one parameter, where one of them has several forms, gets a builder:
for example a serializer that writes to a stream or to a path.
Each form becomes a builder method with one parameter, and cancellation is passed on execution.
Overloads with a single parameter are fine.

We rejected a record that groups the remaining parameters, because such a group has no meaning of
its own. We also rejected builders with a type per stage, because of the API they force on callers.
So a missing required step is found by review and by runtime checks, not by the compiler.
