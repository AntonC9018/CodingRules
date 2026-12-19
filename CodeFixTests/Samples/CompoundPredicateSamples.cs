using SourceGeneration.Testing;

namespace CodingRules;

internal static class CompoundPredicateSamples
{
    public static TestSpan Compound { get; } = TestSpan.Create(
        """id => IsLab(id) && parents.Any(parent => parent == id)""");

    public static TestSpan Deep { get; } = TestSpan.Create(
        """id => parents.All(parent => ids.Any(child => child == parent))""");

    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System.Linq;

        static partial class C
        {
            public static bool Compound(int[] ids, int[] parents) => ids.Any({{InterpolateDiagnostic(Compound, CompoundPredicateAnalyzer.Rule)}});
            public static bool Deep(int[] ids, int[] parents) => ids.Any({{InterpolateDiagnostic(Deep, CompoundPredicateAnalyzer.Rule)}});
        }
        """);

    public const string Accepted = """
        using System;
        using System.Linq;

        static partial class C
        {
            private sealed record Lesson(bool IsLab);
            private sealed record Group(Lesson[] Lessons);

            private static bool Simple(Group[] groups) => groups.Any(group => group.Lessons.Any(lesson => lesson.IsLab));

            private static bool BlockBoundary(int[] ids) => ids.Any(a => ids.Any(b =>
            {
                return ids.Any(c => ids.Any(d => d == c));
            }));

            private static bool NamedBoundary(int[] ids) => ids.Any(a => ids.All(Matches));
            private static bool Matches(int value) => new[] { value }.Any(a => new[] { value }.All(b => b == a));

            private static bool Lookalike(int[] ids) => Fake.Any(ids, id => id > 0 && ids.Any(parent => parent == id));

            private static class Fake
            {
                public static bool Any(int[] source, Func<int, bool> predicate) => true;
            }
        }
        """;

    public const string Runtime = """
        using System.Collections.Generic;

        static partial class C
        {
            private static readonly List<string> Trace = new();

            private static bool IsLab(int id)
            {
                Trace.Add("lab" + id);
                return id > 0;
            }

            public static string Run()
            {
                Trace.Clear();
                Trace.Add(Compound(new[] { 0, 1, 2 }, new[] { 2 }).ToString());
                Trace.Add(Deep(new[] { 0, 1 }, new[] { 0, 1 }).ToString());
                Trace.Add(Deep(new[] { 0 }, new int[0]).ToString());
                Trace.Add(Compound(new int[0], new[] { 0 }).ToString());
                var groups = new[] { new Group(new[] { new Lesson(true) }) };
                Trace.Add(Simple(groups).ToString());
                Trace.Add(BlockBoundary(new[] { 0 }).ToString());
                Trace.Add(NamedBoundary(new[] { 0 }).ToString());
                Trace.Add(Lookalike(new[] { 0 }).ToString());
                return string.Join("|", Trace);
            }
        }
        """;
}
