using SourceGeneration.Testing;

namespace CodingRules;

internal static class TestSpanExtensions
{
    /// <summary>
    /// Places the span at the first occurrence of its text. Use this for theories, which receive
    /// their source as data; otherwise interpolate the span.
    /// </summary>
    public static string Mark(this string source, TestSpan span)
    {
        var start = source.IndexOf(span.Text, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new ArgumentException($"The source doesn't contain '{span.Text}'.", nameof(span));
        }

        return source.Remove(start, span.Text.Length).Insert(start, span.ToString());
    }
}
