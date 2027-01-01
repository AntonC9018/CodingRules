using Xunit;

namespace CodingRules;

public sealed class SimpleArgumentTests
{
    [Theory]
    [InlineData("That(Cache.Of(\"name\", key), Is.SameAs(first));")]
    [InlineData("Box(new Vector3(0, y, 0), new Vector3(a, b, c), Colour(\"C9A66B\"));")]
    [InlineData("Show($\"{a}\", $\"{b}:{c}\");")]
    [InlineData("Show($\"{a}\", key.Trim().Replace(\"a\", \"b\"));")]
    [InlineData("LookRotation(new Vector3(0, y + 1, x), Lerp(a, b, t));")]
    [InlineData("_ = new Segment(new Vector3(a, b, c), new Vector3(c, b, a));")]
    public async Task SeveralArgumentsMayEachDoSimpleWork(string statement)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(Source(statement))
            .RunAsync();
    }

    [Theory]
    [InlineData("Show(Math.Abs(values[i] - Lerp(values[i], values[i + 1], t)), Colour(\"b\"));", 1)]
    [InlineData("Show(MathF.Sin(i * 12.9f + seed) * 43758.5f, Colour(\"b\"));", 1)]
    [InlineData("Show(LookRotation(new Vector3(0, y, x)), Colour(\"b\"));", 1)]
    [InlineData("Show(Colour(\"b\"), LookRotation(new Vector3(0, y, x)));", 1)]
    [InlineData("Show(Colour(Colour(\"a\")), Colour(Colour(\"b\")));", 2)]
    [InlineData("Label($\"{Colour(key)}\", Colour(\"b\"));", 1)]
    public async Task ComposedWorkNextToSimpleWorkKeepsItsFixes(string statement, int count)
    {
        var rule = StatementOperationAnalyzer.NestedRule;
        var test = Fixes.StatementOperations()
            .WithSource(Source(statement))
            .ExpectCompiles()
            .ExpectDiagnosticCount(rule, count);

        foreach (var key in new[] { StatementOperationCodeFixProvider.ExtractKey, StatementOperationCodeFixProvider.ExpandKey })
        {
            await test
                .Fix(rule, key).OnEach()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();
        }
    }

    private static string Source(string statement) => $$"""
        using System;
        class Vector3(float x, float y, float z) { public override string ToString() => $"{x},{y},{z}"; }
        class Segment(Vector3 start, Vector3 end) { public override string ToString() => $"{start}-{end}"; }
        static class Is { public static object SameAs(object value) => value; }
        static class Cache { public static object Of(string name, string key) => name + key; }
        class C
        {
            static string trace = "";
            static void That(object actual, object expected) { }
            static void Box(Vector3 position, Vector3 size, string colour) { }
            static void Show(object first, object second) => trace += $"show {first} {second};";
            static void Label(string first, string second) => trace += $"label {first} {second};";
            static string Colour(string code) { trace += $"colour {code};"; return code + "!"; }
            static float Lerp(float a, float b, float t) { trace += "lerp;"; return a + (b - a) * t; }
            static string LookRotation(Vector3 forward, float angle = 0) { trace += "look;"; return $"{forward}:{angle}"; }
            static void M(float a, float b, float c, float x, float y, float t, float seed, int i, string key, object first, float[] values)
            {
                {{statement}}
            }
            public static string Run()
            {
                trace = "";
                M(1, 2, 3, 4, 5, 0.5f, 7, 0, "key", "first", [1, 2]);
                return trace;
            }
        }
        """;
}
