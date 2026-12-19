using SourceGeneration.Testing;

namespace CodingRules;

internal static class OverloadConfigurationSamples
{
    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System.Collections.Generic;
        using System.IO;
        using System.Threading;
        using System.Threading.Tasks;

        namespace OverloadConfiguration;

        public static class Serializer
        {
            // Two parameters are enough, and static methods count.
            public static void {{InterpolateDiagnostic("Serialize", OverloadConfigurationAnalyzer.Rule)}}(object input, Stream output) { }
            public static void {{InterpolateDiagnostic("Serialize", OverloadConfigurationAnalyzer.Rule)}}(object schedule, string outputPath) { }

            // Four parameters also break CR1000, which is a separate finding.
            public static Task {{InterpolateDiagnostic("Export", OverloadConfigurationAnalyzer.Rule)}}(object input, Stream output, string hash, CancellationToken cancellation) { return Task.CompletedTask; }
            public static Task {{InterpolateDiagnostic("Export", OverloadConfigurationAnalyzer.Rule)}}(object input, string outputPath, string hash, CancellationToken cancellation) { return Task.CompletedTask; }
        }

        public sealed class Renderer
        {
            public void {{InterpolateDiagnostic("Render", OverloadConfigurationAnalyzer.Rule)}}(object input, Stream output) { }
            public void {{InterpolateDiagnostic("Render", OverloadConfigurationAnalyzer.Rule)}}(object input, string outputPath) { }

            // Generic parameter names are not type differences; compare their ordinals.
            public void {{InterpolateDiagnostic("Write", OverloadConfigurationAnalyzer.Rule)}}<T>(IReadOnlyList<T[]> input, Stream output) { }
            public void {{InterpolateDiagnostic("Write", OverloadConfigurationAnalyzer.Rule)}}<U>(IReadOnlyList<U[]> values, string path) { }
        }

        public interface ITupleSerializer
        {
            void {{InterpolateDiagnostic("Save", OverloadConfigurationAnalyzer.Rule)}}((int a, int b) input, Stream output);
            void {{InterpolateDiagnostic("Save", OverloadConfigurationAnalyzer.Rule)}}((int x, int y) input, string path);

            void {{InterpolateDiagnostic("Store", OverloadConfigurationAnalyzer.Rule)}}((int a, int b) input, Stream output);
            void {{InterpolateDiagnostic("Store", OverloadConfigurationAnalyzer.Rule)}}(System.ValueTuple<int, int> input, string path);

            void {{InterpolateDiagnostic("Write", OverloadConfigurationAnalyzer.Rule)}}<T>(IReadOnlyList<((T a, T b) pair, int count)[]> input, Stream output);
            void {{InterpolateDiagnostic("Write", OverloadConfigurationAnalyzer.Rule)}}<U>(IReadOnlyList<System.ValueTuple<System.ValueTuple<U, U>, int>[]> input, string path);
        }
        """);

    public const string Accepted = """
        using System;
        using System.IO;
        using System.Threading;

        namespace OverloadConfiguration;

        public static class Parser
        {
            public static void Parse(string input) { }
            public static void Parse(ReadOnlySpan<char> input) { }
        }

        // A method per option, with one parameter each.
        public sealed class ConfigurationBuilder
        {
            private object? input;
            private object? output;
            public void Input(object value) { input = value; }
            public void Output(Stream value) { output = value; }
            public void Output(string path) { output = path; }
            public void Execute(CancellationToken cancellation)
            {
                if (input is null) throw new InvalidOperationException("Input is required");
                if (output is null) throw new InvalidOperationException("Output is required");
            }
        }

        public class SeparateShapes
        {
            public void Arity(object input, Stream output) { }
            public void Arity(object input, string path, CancellationToken cancellation) { }

            public void Multiple(int input, Stream output) { }
            public void Multiple(long input, string path) { }

            public static void Staticness(object input, Stream output) { }
            public void Staticness(object input, string path) { }

            public void Generic<T>(object input, Stream output) { }
            public void Generic<T, U>(object input, string path) { }

            // Parameter shape must match even when its type is the alternative slot.
            public void Reference(object input, ref Stream output) { }
            public void Reference(object input, string path) { }
            public void Defaults(object input, Stream? output = null) { }
            public void Defaults(object input, string path) { }
            public void Variable(object input, params Stream[] output) { }
            public void Variable(object input, string[] paths) { }
        }

        // Similar names on unrelated or base/derived types do not form a family.
        public class First { public void Save(object input, Stream output) { } }
        public class Second { public void Save(object input, string path) { } }
        public class Derived : First { public void Save(object input, string path) { } }

        public static class Calls
        {
            public static void Use(dynamic target)
            {
                target.Save(new object(), "out");
                Console.WriteLine("{0}", 1);
                Console.WriteLine("{0}", new object());
            }
        }
        """;
}
