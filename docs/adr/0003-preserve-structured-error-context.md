# Keep the context of an error in typed properties

A custom exception exposes what it knows through typed read-only members, and its message only
renders them. A handler can then inspect the failure without parsing text.

CR1600 asks for this, and its fix creates a subtype of the original exception.
The fix must be chosen site by site, without Fix All,
because the new exception type is part of the API: check what catches or serializes it.

The fix formats the message when the exception is created, like most .NET exceptions.
Formatting it in an overridden `Message` would avoid work that nobody reads,
but the text could then change with mutable data or the current culture. This is still open.
