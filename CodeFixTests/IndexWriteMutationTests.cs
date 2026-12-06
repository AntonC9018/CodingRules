using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class IndexWriteMutationTests
{
    [Theory]
    [InlineData("values[index++] = item;", "")]
    [InlineData("buffer.Values[index++] = item;", "var buffer = new Buffer { Values = values };")]
    public async Task IncrementConsumedByAnIndexWriteIsReported(string statement, string setup)
    {
        var assignment = TestSpan.Create(statement.TrimEnd(';'));
        var source = "class Buffer { public int[] Values = new int[1]; } class C { "
            + "static void Write(int[] values, int item) { int index = 0; "
            + setup + statement.Mark(assignment) + " } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectDiagnostic(StatementOperationAnalyzer.CombinedRule, assignment)
            .RunAsync();
    }

    [Theory]
    [InlineData("values[index] = item; index++;", "")]
    [InlineData("buffer.Values[index] = item; index++;", "var buffer = new Buffer { Values = values };")]
    public async Task SeparateIndexWriteAndIncrementAreAccepted(string statement, string setup)
    {
        var source = "class Buffer { public int[] Values = new int[1]; } class C { "
            + "static void Write(int[] values, int item) { int index = 0; "
            + setup + statement + " } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .RunAsync();
    }
}
