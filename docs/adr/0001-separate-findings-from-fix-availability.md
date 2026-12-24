# Report a violation even when there is no safe fix

A rule reports every violation that it can prove, whether or not it can fix it.
Staying silent because a fix is missing would hide a real problem.
Every fix that is offered keeps the behavior of the code: evaluation order, short-circuiting,
comments and the values of caller-information parameters.

CR0001 is the exception: it only reports what it can fix.
Some other rules, such as CR0200 to CR0204 and CR1100, also stay silent when they have no safe fix.
They keep doing so until someone revises them.
