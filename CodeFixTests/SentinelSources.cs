namespace CodingRules;

internal static class SentinelSources
{
    public const string Loop =
        "private static int Search(string[] values, string target) { for (int i = 0; i < values.Length; i++) { if (values[i] == target) return i; } return -1; }";
}
