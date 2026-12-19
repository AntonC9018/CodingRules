# Render structured messages at reporting boundaries

A compound message for people is passed as a named record struct,
and the code that reports it renders the text.
This keeps formatting out of the caller, and makes localization possible.

Short messages, multiline literals and text builders such as a lexer's may stay inline.
There is no rule for this yet: we have not settled which other strings need a message type.
