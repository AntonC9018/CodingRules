# Accept short conditions, and name generated steps with placeholders

Earlier fixes of CR02xx and CR03xx made real code harder to read: they extracted helpers with names
such as `CalculateValue`, copied unchanged values into locals and split short guards.

So the rules accept short conditions and computed arguments whose own inputs are simple,
however many a call has, and the fixes leave simple and unchanged values where they are.

A fix can't know what a step means. A general name that looks final is worse than an obviously
unfinished one, so fixes use `TODO_` names, and CR1700 reports them until they are replaced.
A project that treats warnings as errors therefore can't build until someone names the steps.

The fixes assume that no closure of an enclosing member changes a captured variable in the middle of
an expression.
