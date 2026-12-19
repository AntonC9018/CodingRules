using SourceGeneration.Testing;

namespace CodingRules;

internal static class TupleDataSamples
{
    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System;
        using System.Collections.Generic;

        namespace TupleConsumer;

        public static class CalendarSync
        {
            public static void Run()
            {
                var {{InterpolateDiagnostic("plan", TupleDataAnalyzer.Rule)}} = new List<(string Id, string Action, string? CalendarId, int? DesiredEventIndex)>();
                plan.Add(("event", "delete", null, null));
                foreach (var step in plan)
                {
                    ReportPlanned(step);
                }

                void ReportPlanned({{InterpolateDiagnostic("(string Id, string Action, string? CalendarId, int? DesiredEventIndex)", TupleDataAnalyzer.Rule)}} step)
                {
                    Console.WriteLine(step.Id);
                }
            }

            public static {{InterpolateDiagnostic("IEnumerable<(string Id, string Action, string? CalendarId, int? DesiredEventIndex)>", TupleDataAnalyzer.Rule)}} Plan()
            {
                yield return ("event", "delete", null, null);
            }
        }

        public static class Config
        {
            public static {{InterpolateDiagnostic("ReadOnlySpan<(string From, string To)>", TupleDataAnalyzer.Rule)}} CourseNameUnificationConfig => new[]
            {
                (From: "Dezv. apl. server-side cu Node.js", To: "Node.js"),
                (From: "HTML", To: "HTML și CSS"),
                (From: "Modele design soft", To: "Design Soft"),
            };
        }

        public enum QualificationType { Bachelor }

        public static class PathParser
        {
            private static {{InterpolateDiagnostic("(int? cycle, QualificationType? qualificationType)", TupleDataAnalyzer.Rule)}} ParseQualificationSegment(string segment)
            {
                if (segment.Length == 0)
                {
                    return (null, null);
                }
                return (1, QualificationType.Bachelor);
            }

            public static QualificationType? Parse(string segment)
            {
                var (_, qualificationType) = ParseQualificationSegment(segment);
                return qualificationType;
            }
        }

        public sealed class Schedule
        {
            public FilteredSchedule Filter(int filter) { return new FilteredSchedule(); }
        }
        public sealed class FilteredSchedule { }

        public sealed class FilteredItems<T>(IEnumerable<T> items, Func<T, int, int> producer)
        {
            public {{InterpolateDiagnostic("IEnumerable<(T Item, FilteredSchedule Schedule)>", TupleDataAnalyzer.Rule)}} Filter(Schedule schedule)
            {
                foreach (var it in items)
                {
                    var filter = producer(it, 0);
                    var ret = schedule.Filter(filter);
                    yield return (it, ret);
                }
            }
        }
        """);

    public const string Accepted = """
        using System;
        using System.Collections.Generic;

        namespace TupleConsumer;

        public readonly record struct CellInfo(string? Text);

        public static class CommissionParser
        {
            // The result of a local function may stay a tuple.
            public static void Read(IEnumerable<CellInfo> row)
            {
                IEnumerable<(string Text, CellInfo Cell)> NonEmptyCells()
                {
                    foreach (var cell in row)
                    {
                        var text = cell.Text;
                        if (text is not null)
                        {
                            yield return (text, cell);
                        }
                    }
                }

                var cells = NonEmptyCells();
                foreach (var (text, cell) in cells)
                {
                    Console.WriteLine(text);
                    Console.WriteLine(cell);
                }
            }

            // Local tuples, swaps and LINQ intermediates.
            public static int LocalValues(int left, int right)
            {
                var pair = (left, right);
                (left, right) = (right, left);
                (int Left, int Right) Local() { return pair; }
                var (first, second) = Local();
                return first + second;
            }
        }

        public readonly record struct CourseNameMapping(string From, string To);
        public readonly record struct QualificationSegment(int? Cycle, QualificationType? Type);
        public readonly record struct CalendarPlanStep(string Id, string Action, string? CalendarId, int? DesiredEventIndex);
        public readonly record struct FilteredItem<T>(T Item, FilteredSchedule Schedule);

        // Representative manually migrated shapes are accepted, including record deconstruction.
        public static class NamedData
        {
            public static ReadOnlySpan<CourseNameMapping> Mappings => new CourseNameMapping[] { new("HTML", "HTML și CSS") };

            private static QualificationSegment ParseQualificationSegment(string segment) { return new(1, QualificationType.Bachelor); }

            public static IEnumerable<FilteredItem<T>> Filter<T>(T item)
            {
                yield return new(item, new FilteredSchedule());
            }

            public static void Run()
            {
                var plan = new List<CalendarPlanStep>();
                plan.Add(new("event", "delete", null, null));
                foreach (var step in plan)
                {
                    ReportPlanned(step);
                }
                var (_, qualificationType) = ParseQualificationSegment("1");
                Console.WriteLine(qualificationType);

                void ReportPlanned(CalendarPlanStep step) { Console.WriteLine(step.Id); }
            }
        }
        """;
}
