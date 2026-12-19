using SourceGeneration.Testing;

namespace CodingRules;

internal static class StatementOperationSamples
{
    public static TestSpan Lookup { get; } = TestSpan.Create(
        """new NodeDataKey<T>(new(action["key"]!.GetValue<string>().Split('.')[0]))""");

    private static TestSpan OutcomeResult { get; } = TestSpan.Create(
        """new Result(outcomes.Any(x => x == "completed") ? 6 : 1, ["Output streaming failed. Completed actions remain applied; inspect the destination before another apply."], false)""");

    private static TestSpan ProfilePath { get; } = TestSpan.Create(
        """profile is null ? new[] { "defaults" }.Concat(parts).ToArray() : new[] { "profiles", profile }.Concat(parts).ToArray()""");

    private static TestSpan TypeArgument { get; } = TestSpan.Create("value.GetGenericArguments()[0]");

    private static TestSpan ComparerCheck { get; } = TestSpan.Create(
        $"""length != 0 && provider.GetService(typeof(IKeyEqualityComparer<>).MakeGenericType({InterpolateDiagnostic(TypeArgument, StatementOperationAnalyzer.NestedRule)})) is null""");

    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Linq;
        using System.Text.Json.Nodes;

        public static class C
        {
            private sealed class CliOutputStreamingException(string message, Exception inner) : Exception(message, inner);
            private sealed class CalendarStreamingException(Result result, Exception inner) : Exception("stream", inner)
            {
                public int Exit => result.Exit;
            }
            private sealed record Result(int Exit, string[] Errors, bool ReportRemaining);
            private sealed record Key(string Value);
            private sealed record NodeDataKey<T>(Key Key);
            private sealed class Node { public Key GetOrAdd<T>(NodeDataKey<T> key) => key.Key; }
            private interface IKeyEqualityComparer<T> { }
            private sealed class Provider : IServiceProvider { public object? GetService(Type serviceType) => null; }
            private static Exception StreamingFailure(Exception inner) => inner;
            private static string ResolvePath(string path) => Path.GetFullPath(path);

            private static void Fail(Exception ex)
            {
                throw StreamingFailure(new CliOutputStreamingException("Calendar output streaming failed.", ex)); // Accepted: one simple constructed argument.
            }

            private static Exception Failure(string[] outcomes, Exception inner) => new CalendarStreamingException({{InterpolateDiagnostic(OutcomeResult, StatementOperationAnalyzer.ConditionalRule)}}, inner);

            private static string DirectoryPath(string? selected)
            {
                var path = selected is { } cache ? ResolvePath(cache) : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), // Accepted: one simple call argument.
                    "ScheduleLib", "cache");
                return path;
            }

            private static Key Lookup<T>(Node node, JsonObject action) =>
                node.GetOrAdd({{InterpolateDiagnostic(Lookup, StatementOperationAnalyzer.NestedRule)}});

            private static string[] SettingsPath(string? profile, string[] parts)
            {
                var path = {{InterpolateDiagnostic(ProfilePath, StatementOperationAnalyzer.ConditionalRule)}};
                return path;
            }

            private static bool HasComparer(IServiceProvider provider, Type value, int length)
            {
                if ({{InterpolateDiagnostic(ComparerCheck, InlineConditionAnalyzer.OperationsRule)}})
                    return false;
                return true;
            }

            public static string Run()
            {
                var trace = "";
                var inner = new Exception();
                try { Fail(inner); }
                catch (CliOutputStreamingException error) { trace += ReferenceEquals(error.InnerException, inner) + ";"; }
                var completed = Failure(["completed"], inner);
                var pending = Failure([], inner);
                trace += ((CalendarStreamingException)completed).Exit + ":" + ((CalendarStreamingException)pending).Exit + ";";
                var suppliedDirectory = DirectoryPath(".");
                var defaultDirectory = DirectoryPath(null);
                if (suppliedDirectory.Length == 0) throw new InvalidOperationException();
                trace += defaultDirectory.EndsWith("cache") ? "paths;" : "wrong;";
                var action = new JsonObject { ["key"] = "section.value" };
                var node = new Node();
                var key = Lookup<object>(node, action);
                trace += key.Value + ";";
                var defaults = SettingsPath(null, ["key"]);
                var profile = SettingsPath("user", ["key"]);
                trace += string.Join("/", defaults) + ":" + string.Join("/", profile) + ";";
                var provider = new Provider();
                var skipped = HasComparer(provider, typeof(int), 0);
                var missing = HasComparer(provider, typeof(List<int>), 1);
                return trace + skipped + ":" + missing;
            }
        }
        """);

    public const string Accepted = """"
        using System;
        using System.Linq;
        using System.Runtime.CompilerServices;
        using System.Threading;
        using System.Threading.Tasks;

        public static class Accepted
        {
            private sealed class Options
            {
                public int[] WeeklyLessons { get; set; } = [];
                public int[] Groups { get; set; } = [];
                public TimeSpan LessonDuration { get; set; }
                public int[] TimeSlotStarts { get; set; } = [];
            }
            private static int[] CreateDefaultTimeSlots() => [];
            private static Options Defaults() => new()
            {
                WeeklyLessons = [], Groups = [], LessonDuration = TimeSpan.FromMinutes(90), TimeSlotStarts = CreateDefaultTimeSlots(),
            };
            private interface ISlugProvider { Task<string> SlugMap(CancellationToken cancellationToken); }
            private sealed class Services { public T GetRequiredService<T>() => default!; }
            private sealed class Context { public Services Services { get; } = new(); public CancellationToken CancellationToken { get; } }
            private static async Task<string> Slugs(Context c)
            {
                var slugLookup = await c.Services.GetRequiredService<ISlugProvider>()
                    .SlugMap(cancellationToken: c.CancellationToken);
                return slugLookup;
            }
            private static string[] LinearPipeline(string[] parts) => new[] { "defaults" }.Concat(parts).ToArray();
            private static int SimpleDecision(bool flag) => flag ? 6 : 1;
            private static string MultilineLiteral() => """
                accepted multiline
                literal
                """;
            private sealed record Token(int Type, ReadOnlyMemory<char> Value);
            private static class TokenTypeLabels { public static string Get(int type) => "token"; }
            private sealed class ListStringBuilder { public void Append(Handler handler) { } }
            [InterpolatedStringHandler]
            public ref struct Handler
            {
                public Handler(int literalLength, int formattedCount) { }
                public void AppendLiteral(string value) { }
                public void AppendFormatted(string value) { }
                public void AppendFormatted(ReadOnlySpan<char> value) { }
            }
            private static void Lexer(ListStringBuilder list, Token t)
            {
                var type = TokenTypeLabels.Get(t.Type);
                list.Append($"{type} - {t.Value.Span}");
            }
            private sealed record Argument(int Value, string[] Labels);
            private static void UseArgument(Argument value, int extra = 0) { }
            private static void SingleConstructionArguments()
            {
                UseArgument(new Argument(1, ["label"]));
                UseArgument(value: new(2, ["label"]), extra: 3);
            }

            private static double Midpoint(double start, double end) => (start + end) / 2;
            private static double SquaredLength(double dx, double dy) => dx * dx + dy * dy;
            private static int InclusiveLength(int start, int end) => end - start + 1;
            private static int RecurrenceSpan(int interval, int count) => interval * (count - 1);
            private static uint RemainingBits(uint bits, uint ignored) => bits & ~ignored;
            private static int Width(int start, int end) => (int) ((long) end - start + 1);
        }
        """";
}
