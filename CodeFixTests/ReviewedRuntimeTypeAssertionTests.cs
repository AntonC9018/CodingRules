using Xunit;

namespace CodingRules;

public sealed class ReviewedRuntimeTypeAssertionTests
{
    [Theory]
    [InlineData("value.GetType().IsAssignableTo(typeof(string))")]
    [InlineData("value is null || value.GetType().IsAssignableTo(typeof(string))")]
    public async Task AcceptedRuntimeTypeAssertionsRemainInline(string condition)
    {
        var source = "using System.Diagnostics; class C { static void M(object value) { Debug.Assert("
            + condition + ", \"The value must support the contract.\"); } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectCompiles()
            .RunAsync();
    }

    [Theory]
    [InlineData("Check(GetContract(1).IsAssignableFrom(value.GetType()))")]
    [InlineData("System.Diagnostics.Debug.Assert(GetValue().GetType().IsAssignableTo(GetContract(1)), \"message\")")]
    [InlineData("System.Diagnostics.Debug.Assert(value.GetType().IsAssignableTo(GetContract(1)), \"message\")")]
    public async Task OtherComputedAssertionsRetainFindings(string call)
    {
        var source = "class C { static object GetValue() => new(); "
            + "static System.Type GetContract(int index) => typeof(string); static void Check(bool value) {} "
            + "static void M(object value) { " + call + "; } }";

        await Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule)
            .RunAsync();
    }
}
