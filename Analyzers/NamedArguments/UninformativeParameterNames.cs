using System;
using System.Collections.Generic;
using System.Linq;

namespace CodingRules;

/// <summary>
/// Parameter names that say no more than the position of the argument: single
/// letters (<c>x, y</c>), one stem with numbers (<c>val1, val2</c>) and the two
/// sides of an operation (<c>lhs, rhs</c>).
/// </summary>
internal static class UninformativeParameterNames
{
    private static readonly char[] Digits = "0123456789".ToCharArray();

    private static readonly string[][] OperandPairs =
    {
        new[] { "lhs", "rhs" },
        new[] { "left", "right" },
    };

    public static bool Cover(IReadOnlyCollection<string> reported, IReadOnlyCollection<string> allOfMethod)
    {
        if (reported.All(IsSingleLetter))
        {
            return true;
        }

        if (ShareNumberedStem(reported, allOfMethod))
        {
            return true;
        }

        if (AreOperandPair(reported))
        {
            return true;
        }

        return false;
    }

    // Next to another name, left and right can be sides of a rectangle or ends of a range.
    private static bool AreOperandPair(IReadOnlyCollection<string> reported)
    {
        var names = new HashSet<string>(reported, StringComparer.Ordinal);
        return OperandPairs.Any(names.SetEquals);
    }

    private static bool IsSingleLetter(string name) => name.Length == 1 && char.IsLetter(name[0]);

    private static bool ShareNumberedStem(IReadOnlyCollection<string> reported, IReadOnlyCollection<string> allOfMethod)
    {
        var stems = reported.Select(NumberedStem).Distinct(StringComparer.Ordinal).ToArray();
        if (stems.Length != 1)
        {
            return false;
        }

        if (stems[0] is not { } stem)
        {
            return false;
        }

        // The number only counts arguments when another parameter has the same stem.
        // In a lone name such as utf8 it is part of the meaning.
        if (allOfMethod.Count(name => NumberedStem(name) == stem) < 2)
        {
            return false;
        }

        return true;
    }

    private static string? NumberedStem(string name)
    {
        var stem = name.TrimEnd(Digits);
        if (stem.Length == name.Length)
        {
            return null;
        }

        return stem;
    }
}
