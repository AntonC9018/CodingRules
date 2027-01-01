using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class DiscardedMutationTests
{
    private const string Prelude = """
        using System;
        using System.Threading.Tasks;
        class Light { public bool Enabled; public int Index { get; set; } public Action<float>? Changed; }
        class C
        {
            static int count; static int total; static int used; static float last; static string? text;
            static readonly int[] items = new int[8];
            static readonly Light light = new();
            static void Run(Action<float> report) => report(1f);
            static void Own(Action action) => action();
            static void Toggle(Action off, Action on) { off(); on(); }
            static void Each(Action<Light, int> visit) => visit(light, 0);
            static void Pick(Action action) => action();
            static void Pick(Func<string> function) => function();
            static void Start(Func<Task> start) => start();
            static void StartValue(Func<ValueTask> start) => start();

        """;

    [Theory]
    [InlineData("Run(speed => last = speed);")]
    [InlineData("Run(delegate (float speed) { last = speed; });")]
    [InlineData("light.Changed = value => last = Math.Clamp(value, 0f, 1f);")]
    [InlineData("Run(_ => text = null);")]
    [InlineData("Toggle(() => light.Enabled = false, () => light.Enabled = true);")]
    [InlineData("Each((look, i) => look.Index = i);")]
    [InlineData("Own(() => count++);")]
    [InlineData("Own(() => --count);")]
    [InlineData("Own(() => items[0] = 1);")]
    [InlineData("Own(() => count = total = 1);")]
    [InlineData("Own(() => count = light.Enabled ? 1 : 2);")]
    [InlineData("Pick(() => count++);")]
    [InlineData("Action action = (() => count++);")]
    [InlineData("var action = (Action)(() => count++);")]
    [InlineData("var action = void () => count++;")]
    [InlineData("Action action = async () => count++;")]
    [InlineData("Start(async () => count++);")]
    [InlineData("StartValue(async () => count = 1);")]
    public async Task WholeBodyMutationOfANonReturningLambdaIsAccepted(string statement)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(Prelude + "static void M() { " + statement + " } }")
            .RunAsync();
    }

    [Theory]
    [InlineData("static void Set(int value) => count = value;")]
    [InlineData("static void Add() => count++;")]
    [InlineData("static void M() { Set(1); void Set(int value) => count = value; }")]
    [InlineData("static int Value { get => count; set => count = value; }")]
    [InlineData("int Value { get => count; init => count = value; }")]
    [InlineData("event Action Changed { add => count++; remove => count--; }")]
    [InlineData("C() => count = 1;")]
    [InlineData("~C() => count--;")]
    [InlineData("static async Task Add() => count++;")]
    public async Task WholeBodyMutationOfANonReturningMemberIsAccepted(string member)
    {
        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(Prelude + member + " }")
            .RunAsync();
    }

    [Theory]
    [InlineData("Func<int> next = () => ", "count++", ";")]
    [InlineData("Func<int, int> set = value => ", "count = value", ";")]
    [InlineData("var next = () => ", "count++", ";")]
    [InlineData("Func<Task<int>> next = async () => ", "count++", ";")]
    [InlineData("Own(() => ", "items[used++] = 1", ");")]
    [InlineData("Run(x => ", "last = count++ + x", ");")]
    [InlineData("Start(async () => ", "items[used++] = 1", ");")]
    [InlineData("var name = ", "\"name_\" + count++", ";")]
    [InlineData("var item = items[", "count++ % items.Length", "];")]
    public async Task ConsumedMutationIsReported(string before, string reported, string after)
    {
        var mutation = TestSpan.Create(reported);
        var source = $$"""
            {{Prelude}}static void M() { {{before}}{{mutation}}{{after}} } }
            """;

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule, mutation)
            .RunAsync();
    }

    [Theory]
    [InlineData("Action write = () => items[used++] = 7; write();")]
    [InlineData("Func<Task> write = async () => items[used++] = 7; write().Wait();")]
    [InlineData("Func<ValueTask> write = async () => items[used++] = 7; write().AsTask().Wait();")]
    [InlineData("async Task Write() => items[used++] = 7; Write().Wait();")]
    public async Task ExpandingANonReturningBodyDoesNotReturnTheValue(string body)
    {
        await Fixes.StatementOperations()
            .WithSource(Prelude.Replace("class C", "public class C") + "public static string Run() { " + body + " return items[0] + \":\" + used; } }")
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule)
            .ExpectOutput("7:1")
            .Fix(StatementOperationAnalyzer.CombinedRule, StatementOperationCodeFixProvider.ExpandKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
