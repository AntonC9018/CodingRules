using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class UninformativeParameterNameTests
{
    private const string LibrarySource = """
        namespace Library;

        public class Vector
        {
            public Vector(float x, float y, float z) { }
            public Vector(float x, float y, float z, float w) { }
        }

        public class Color
        {
            public Color(float r, float g, float b, float a) { }
        }

        public class Range
        {
            public Range(int first, int last) { }
        }

        public delegate float Operation(float a, float b);

        public static class Api
        {
            public static float Dot(float x, float y) => x + y;
            public static float Dot(Vector x, Vector y) => 0;
            public static float Max(float a, float b) => a + b;
            public static float Larger(float val1, float val2) => val1 + val2;
            public static T Choose<T>(T a, T b) => a;
            public static float Distance(this float origin, int x, int y) => origin;
            public static void SinCos(float x, out float s, out float c) { s = x; c = x; }
            public static void Split(float value, out float whole, out float fraction) { whole = value; fraction = value; }
            public static float Clamp(float valueToClamp, float lowerBound, float upperBound) => valueToClamp;
            public static float Angle(float from, float to) => from + to;
            public static float Scale(float x, float y, float factor) => x + y + factor;
            public static float Length(float x1, float y1, float x2, float y2) => x1 + y1 + x2 + y2;
            public static float Weigh(float x, float val1, float val2) => x + val1 + val2;
            public static int Decode(int utf8, int offset) => utf8 + offset;
            public static int Join(int path1, int root, int path2 = 0) => path1 + root + path2;
            public static float Add(this float val1, float val2, float factor) => val1 + val2 + factor;
            public static float Mix(int firstStep, int lastStep, float a, float b) => a + b;
            public static float Cross(Vector lhs, Vector rhs) => 0;
            public static float Subtract(float left, float right) => left - right;
            public static float SubtractFrom(float right, float left) => left - right;
            public static float Frame(float left, float top, float right, float bottom) => left + top + right + bottom;
            public static float Between(float left, float right, float factor) => left + right + factor;
            public static float Shift(float left, float amount) => left + amount;
            public static float Combine(float lhs, float right) => lhs + right;
            public static float Blend(float a, float b, int firstStep, int lastStep) => a + b;
        }
        """;

    [Theory]
    [InlineData("Api.Dot(1f, 2f)")]
    [InlineData("Api.Dot(vector, vector)")]
    [InlineData("Api.Max(1f, 2f)")]
    [InlineData("Api.Larger(1f, 2f)")]
    [InlineData("Api.Larger(val1: 1f, 2f)")]
    [InlineData("Api.Choose(1, 2)")]
    [InlineData("1f.Distance(1, 2)")]
    [InlineData("Api.SinCos(1f, out var sin, out var cos)")]
    [InlineData("Api.Scale(1f, 2f, factor: 3f)")]
    [InlineData("Api.Join(1, root: 2)")]
    [InlineData("1f.Add(2f, factor: 3f)")]
    [InlineData("operation(1f, 2f)")]
    [InlineData("function(1, 2)")]
    [InlineData("string.Concat(\"a\", \"b\")")]
    [InlineData("System.Nullable.Compare<int>(1, 2)")]
    [InlineData("new Vector(1f, 2f, 3f)")]
    [InlineData("new Vector(1f, 2f, 3f, 4f)")]
    [InlineData("new Color(1f, 2f, 3f, 4f)")]
    [InlineData("Api.Cross(vector, vector)")]
    [InlineData("Api.Subtract(1f, 2f)")]
    [InlineData("Api.Between(1f, 2f, factor: 3f)")]
    public async Task AcceptsUninformativeNamesOfOtherAssemblies(string call)
    {
        foreach (var project in await ConsumerProjects())
        {
            await Analyzers.For<NamedArgumentAnalyzer>(project)
                .WithSource(Consumer(call))
                .RunAsync();
        }
    }

    [Theory]
    [InlineData("Api.Clamp", "(1f, 2f, 3f)", "(valueToClamp: 1f, lowerBound: 2f, upperBound: 3f)")]
    [InlineData("Api.Angle", "(1f, 2f)", "(@from: 1f, to: 2f)")]
    [InlineData("Api.Split", "(1f, out var whole, out var fraction)", "(value: 1f, whole: out var whole, fraction: out var fraction)")]
    [InlineData("Api.Scale", "(1f, 2f, 3f)", "(x: 1f, y: 2f, factor: 3f)")]
    [InlineData("Api.Length", "(1f, 2f, 3f, 4f)", "(x1: 1f, y1: 2f, x2: 3f, y2: 4f)")]
    [InlineData("Api.Weigh", "(1f, 2f, 3f)", "(x: 1f, val1: 2f, val2: 3f)")]
    [InlineData("Api.Decode", "(1, 2)", "(utf8: 1, offset: 2)")]
    [InlineData("Api.Decode", "(1, offset: 2)", "(utf8: 1, offset: 2)")]
    [InlineData("Api.Blend", "(1f, 2f, 3, 4)", "(1f, 2f, firstStep: 3, lastStep: 4)")]
    [InlineData("new Range", "(1, 2)", "(first: 1, last: 2)")]
    [InlineData("Api.Frame", "(1f, 2f, 3f, 4f)", "(left: 1f, top: 2f, right: 3f, bottom: 4f)")]
    [InlineData("Api.Between", "(1f, 2f, 3f)", "(left: 1f, right: 2f, factor: 3f)")]
    [InlineData("Api.SubtractFrom", "(1f, 2f)", "(right: 1f, left: 2f)")]
    [InlineData("Api.Shift", "(1f, 2f)", "(left: 1f, amount: 2f)")]
    [InlineData("Api.Combine", "(1f, 2f)", "(lhs: 1f, right: 2f)")]
    public async Task NamesArgumentsWhenAnyNameIsInformative(string target, string arguments, string named)
    {
        foreach (var project in await ConsumerProjects())
        {
            var text = await FixedText(project, Consumer(target + arguments), arguments);
            Assert.Contains(target + named, text);
        }
    }

    // Before C# 7.2 a positional argument can't follow a named one.
    [Fact]
    public async Task OldLanguageAlsoNamesUninformativeParametersAfterReportedOnes()
    {
        const string arguments = "(1, 2, 3f, 4f)";
        foreach (var project in await ConsumerProjects())
        {
            var oldLanguage = project
                .WithLanguageVersion(LanguageVersion.CSharp7_1)
                .WithNullable(NullableContextOptions.Disable);
            var text = await FixedText(oldLanguage, Consumer("Api.Mix" + arguments), arguments);
            Assert.Contains("Api.Mix(firstStep: 1, lastStep: 2, a: 3f, b: 4f)", text);
        }
    }

    [Theory]
    [InlineData("static float Dot(float x, float y) => x + y;", "Dot", "(1f, 2f)", "(x: 1f, y: 2f)")]
    [InlineData("static float Larger(float val1, float val2) => val1 + val2;", "Larger", "(1f, 2f)", "(val1: 1f, val2: 2f)")]
    [InlineData("static float Dot(float lhs, float rhs) => lhs * rhs;", "Dot", "(1f, 2f)", "(lhs: 1f, rhs: 2f)")]
    [InlineData("static float Subtract(float left, float right) => left - right;", "Subtract", "(1f, 2f)", "(left: 1f, right: 2f)")]
    [InlineData("static void SinCos(float x, out float s, out float c) { s = x; c = x; }", "SinCos", "(1f, out _, out _)", "(x: 1f, s: out _, c: out _)")]
    [InlineData("class Vector { public Vector(float x, float y) { } }", "new Vector", "(1f, 2f)", "(x: 1f, y: 2f)")]
    [InlineData("delegate float Operation(float a, float b); static Operation operation = null!;", "operation", "(1f, 2f)", "(a: 1f, b: 2f)")]
    public async Task NamesArgumentsOfDeclarationsInTheSameAssembly(string declaration, string target, string arguments, string named)
    {
        var source = $$"""
            class C
            {
                {{declaration}}
                static void F() { {{target}}{{arguments}}; }
            }
            """;

        var text = await FixedText(Projects.WithAttributes, source, arguments);
        Assert.Contains(target + named, text);
    }

    private static async Task<string> FixedText(RoslynTestProject project, string source, string arguments)
    {
        var span = TestSpan.Create(arguments);
        var outcome = await Fixes.NamedArguments()
            .InProject(project)
            .WithSource(source.Mark(span))
            .ExpectCompiles()
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, span)
            .Fix(NamedArgumentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
        return outcome.Text;
    }

    private static string Consumer(string call) => $$"""
        using Library;

        class C
        {
            static void F(Vector vector, Operation operation, System.Func<int, int, int> function)
            {
                {{call}};
            }
        }
        """;

    // A project reference is metadata on the command line and a compilation in the IDE.
    private static async Task<RoslynTestProject[]> ConsumerProjects()
    {
        var metadata = Projects.WithAttributes.CompileReference("Library", LibrarySource);
        var library = await Analyzers.For<NamedArgumentAnalyzer>(Projects.WithAttributes)
            .WithSource(LibrarySource)
            .RunAsync();
        var compilation = await library.Document.Project.GetCompilationAsync();
        var projectReference = compilation!.WithAssemblyName("Library").ToMetadataReference();
        return
        [
            Projects.WithAttributes.WithReference(metadata),
            Projects.WithAttributes.WithReference(projectReference),
        ];
    }
}
