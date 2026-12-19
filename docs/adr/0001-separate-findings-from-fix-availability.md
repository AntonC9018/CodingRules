# Report a violation even when there is no safe fix

A rule reports every violation that it can prove, whether or not it can fix it.
Staying silent because a fix is missing would hide a real problem.
Every fix that is offered keeps the behavior of the code.

CR0001 is the exception: it only reports what it can fix.
