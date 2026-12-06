using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

namespace CodingRules;

/// <summary>
/// Reads the findings which a consumer fixture declares in comments such as <c>// CR1300: text</c>.
/// Real builds compile these fixtures too, so they can't contain test markup.
/// </summary>
internal static class FindingMarkers
{
    private static readonly Regex Marker = new("// (?<id>CR[0-9]{4}): (?<text>.+)$");

    /// <summary>Expects each finding to start at the given text of its line, in the main source.</summary>
    public static IEnumerable<DiagnosticResult> Read(string source)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var marker = Marker.Match(lines[index]);
            if (marker.Success)
            {
                yield return CreateResult(lines[index], index + 1, marker);
            }
        }
    }

    private static DiagnosticResult CreateResult(string line, int lineNumber, Match marker)
    {
        var code = line[..marker.Index];
        var text = marker.Groups["text"].Value.Trim();
        var column = code.IndexOf(text, StringComparison.Ordinal);
        if (column < 0)
        {
            throw new InvalidOperationException($"Line {lineNumber} doesn't contain '{text}'.");
        }

        return new DiagnosticResult(marker.Groups["id"].Value, DiagnosticSeverity.Warning)
            .WithOptions(DiagnosticOptions.IgnoreAdditionalLocations)
            .WithLocation(lineNumber, column + 1);
    }
}
