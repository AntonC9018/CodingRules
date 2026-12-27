# Tuples as data (CR0900)

A tuple in a method's result or parameter, or as the element of a stored collection, travels away
from the code that gives its parts meaning. Use a named record struct there.

A local function may return a tuple, since its caller is next to it. Purely local tuples, such as a
local variable or swap, aren't reported.

There is no fix, because the type needs a name and its callers may depend on deconstruction,
equality or the serialized form.
