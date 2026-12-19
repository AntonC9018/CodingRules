using SourceGeneration.Testing;

namespace CodingRules;

internal static class RepeatedFormattingSamples
{
    private const string CalendarEnd = """
        .ToString(
                        "o",
                        System.Globalization.CultureInfo.InvariantCulture)
        """;

    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System;
        using System.Globalization;
        using static System.Globalization.CultureInfo;

        namespace RepeatedFormatting;

        public sealed class CalendarEvent
        {
            public EventDateTime? Start { get; set; }
            public EventDateTime? End { get; set; }
        }

        public sealed class EventDateTime
        {
            public DateTimeOffset? DateTimeDateTimeOffset { get; set; }
        }

        public static class Findings
        {
            public static object Calendar(CalendarEvent ev)
            {
                return new
                {
                    start = ev.Start?.DateTimeDateTimeOffset?.ToString(
                        "o",
                        System.Globalization.CultureInfo.InvariantCulture),
                    end = ev.End?.DateTimeDateTimeOffset?{{InterpolateDiagnostic(CalendarEnd, RepeatedFormattingAnalyzer.Rule)}},
                };
            }

            public static void Direct(DateTime start, DateTime end)
            {
                _ = start.ToString("o", InvariantCulture);
                _ = {{InterpolateDiagnostic("""end.ToString("o", CultureInfo.InvariantCulture)""", RepeatedFormattingAnalyzer.Rule)}};
            }

            public static void Nullable(DateTimeOffset? start, DateTimeOffset? end, DateTimeOffset? other)
            {
                _ = start?.ToString("o", InvariantCulture);
                _ = end?{{InterpolateDiagnostic(""".ToString("o", InvariantCulture)""", RepeatedFormattingAnalyzer.Rule)}};
                _ = other?{{InterpolateDiagnostic(""".ToString("o", InvariantCulture)""", RepeatedFormattingAnalyzer.Rule)}};
            }

            public static void SharedProvider(DateTimeOffset start, DateTimeOffset end, IFormatProvider provider)
            {
                _ = start.ToString("o", provider);
                _ = {{InterpolateDiagnostic("""end.ToString("o", provider)""", RepeatedFormattingAnalyzer.Rule)}};
            }

            public static void DefaultProvider(DateTime start, DateTime end)
            {
                _ = start.ToString(null, null);
                _ = {{InterpolateDiagnostic("""end.ToString(null, null)""", RepeatedFormattingAnalyzer.Rule)}};
            }

            public static void Branches(bool first, DateTime start, DateTime end)
            {
                if (first) _ = start.ToString("o", InvariantCulture);
                else _ = {{InterpolateDiagnostic("""end.ToString("o", InvariantCulture)""", RepeatedFormattingAnalyzer.Rule)}};
            }
        }
        """);

    public const string Accepted = """
        using System;
        using System.Diagnostics.CodeAnalysis;
        using System.Globalization;

        namespace RepeatedFormatting;

        public static class Accepted
        {
            public static void DifferentFormats(DateTime start, DateTime end)
            {
                _ = start.ToString("o", CultureInfo.InvariantCulture);
                _ = end.ToString("d", CultureInfo.InvariantCulture);
            }

            public static void DifferentProviders(DateTime start, DateTime end)
            {
                _ = start.ToString("o", CultureInfo.InvariantCulture);
                _ = end.ToString("o", CultureInfo.CurrentCulture);
            }

            public static void DifferentShapes(DateTime start, DateTime? end, DateTimeOffset offset)
            {
                _ = start.ToString("o", CultureInfo.InvariantCulture);
                _ = end?.ToString("o", CultureInfo.InvariantCulture);
                _ = offset.ToString("o", CultureInfo.InvariantCulture);
            }

            // These are independent product policies, despite today's matching format.
            public static string FormatAuditTimestamp(DateTime value) => value.ToString("o", CultureInfo.InvariantCulture);
            public static string FormatExportTimestamp(DateTime value) => value.ToString("o", CultureInfo.InvariantCulture);

            [SuppressMessage("Readability", "CR1300", Justification = "Audit and export timestamps have independent versioning policies.")]
            public static void SeparatePolicies(DateTime audit, DateTime export)
            {
                _ = audit.ToString("o", CultureInfo.InvariantCulture);
                _ = export.ToString("o", CultureInfo.InvariantCulture);
            }

            public static void ScopedPolicies(DateTime audit, DateTime export)
            {
                _ = audit.ToString("o", CultureInfo.InvariantCulture);
        #pragma warning disable CR1300 // Export policy is versioned independently of audit policy.
                _ = export.ToString("o", CultureInfo.InvariantCulture);
        #pragma warning restore CR1300
            }

            public static void SeparateCallables(DateTime start, DateTime end)
            {
                _ = start.ToString("o", CultureInfo.InvariantCulture);
                string Local() => end.ToString("o", CultureInfo.InvariantCulture);
                Func<string> deferred = () => end.ToString("o", CultureInfo.InvariantCulture);
                _ = Local();
                _ = deferred;
            }
        }
        """;
}
