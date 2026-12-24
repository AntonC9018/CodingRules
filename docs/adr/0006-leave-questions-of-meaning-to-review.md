# Leave questions of meaning to review

A rule reports only what the code itself shows. These need someone who knows the intent, so they are
in the standards or the agent guidance, without a diagnostic or with one that has no fix:

- Whether similar code is the same concept (CR1300 only points at candidates).
- Whether a formula is cohesive. Counting operators reported good formulas, so we removed that.
- Why a constructor overload exists. One added for tests looks like any other.
- Whether a returned value such as `-1` means that nothing was found. Names and comparisons don't
  prove it, so CR0600 and CR0601 only know `IndexOf` and `LastIndexOf` of a string or list,
  and loops that return an index or `-1`.
- How many steps a block lambda may have. We removed CR0401, which counted them.
