using Xunit;

namespace CodingRules;

public sealed class StatementOperationNullableSuppressionTests
{
    [Theory]
    [InlineData("null", "\"target\"", StatementOperationCodeFixProvider.ExtractKey, StatementOperationCodeFixProvider.ExpandKey)]
    [InlineData("\"source\"", "null", StatementOperationCodeFixProvider.ExpandKey)]
    public async Task ConditionalNameofExceptionArgumentsKeepBindingAndRuntime(string source, string target, params string[] keys)
    {
        var code = """
            class C
            {
                public static string Run()
                {
                    string? from = SOURCE;
                    string? to = TARGET;
                    try
                    {
                        throw new System.ArgumentNullException(from == null ? nameof(from) : nameof(to));
                    }
                    catch (System.ArgumentNullException error)
                    {
                        return error.ParamName!;
                    }
                }
            }
            """.Replace("SOURCE", source).Replace("TARGET", target);

        var test = Fixes.StatementOperations()
            .WithSource(code)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.ConditionalRule)
            .ExpectFixes(StatementOperationAnalyzer.ConditionalRule, span: null, keys);

        foreach (var key in keys)
        {
            await test
                .Fix(StatementOperationAnalyzer.ConditionalRule, key).OnSingle()
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .ExpectSameOutput()
                .RunAsync();
        }
    }

    [Theory]
    [InlineData("\"directory/file\"")]
    [InlineData("null")]
    public async Task SuppressedNullableCallHasSavedBehaviorPreservingActions(string input)
    {
        var code = """
            class C
            {
                static string Use(string first, string second) => first + second;
                public static string Run()
                {
                    return Use("prefix:", System.IO.Path.GetDirectoryName(INPUT)!);
                }
            }
            """.Replace("INPUT", input);

        await Fixes.StatementOperations()
            .WithSource(code)
            .ExpectCompiles()
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule)
            .ExpectFixes(
                StatementOperationAnalyzer.NestedRule,
                span: null,
                StatementOperationCodeFixProvider.ExtractKey)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
