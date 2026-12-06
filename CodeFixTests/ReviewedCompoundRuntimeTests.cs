using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedCompoundRuntimeTests
{
    [Fact]
    public async Task ConfigPatternKeepsProfilesScopeAndBranchOutcomes()
    {
        // The pinned three-clause guard is accepted; a fourth clause keeps it reportable.
        var condition = TestSpan.Create(
            "exit == Success && verb == \"profiles\" && verb.Length > 0 && data is IReadOnlyList<string> profiles");
        var source = ReviewedCompoundConditionTests.Config.Replace("class C", "public class C")
            .Replace("&& data is", "&& verb.Length > 0 && data is")
            .Replace("const int Success = 0;", """
                const int Success = 0;
                public static string Run()
                {
                    var c = new C();
                    return c.Finish(0, "profiles", new[] { "one", "two" }) + ":"
                        + c.Finish(1, "profiles", new[] { "one" }) + ":"
                        + c.Finish(0, "other", new[] { "one" }) + ":"
                        + c.Finish(0, "profiles", new object()) + ":"
                        + c.Finish<object?>(0, "profiles", null);
                }
                """)
            .Mark(condition);

        await FixAndVerifyAsync(
            source,
            InlineConditionAnalyzer.ExcessRule,
            condition,
            InlineConditionCodeFixProvider.ExpandKey);
    }

    [Fact]
    public async Task JsonFailureGuardsKeepOutAssignmentsAndFailureTiming()
    {
        var condition = TestSpan.Create(ReviewedCompoundConditionTests.JsonCondition);
        var source = ReviewedCompoundConditionTests.Json.Replace("class C", "public class C")
            .Replace("const int Success = 0;", """
                const int Success = 0;
                static int failures;
                static JsonException Failure() { failures++; return new JsonException("invalid"); }
                public static string Run()
                {
                    string result = "";
                    foreach (var json in new[] { "{}", "{\"key\":1}", "{\"key\":\"k\"}",
                        "{\"key\":\"k\",\"operation\":true}", "{\"key\":\"k\",\"operation\":\"remove\"}" })
                    {
                        try { result += new C().ValidateOperation((JsonObject)JsonNode.Parse(json)!); }
                        catch (JsonException e) { result += e.Message; }
                    }
                    return result + failures;
                }
                """)
            .Replace("new JsonException(\"Operation requires string key and operation members.\")", "Failure()")
            .Mark(condition);

        var outcome = await FixAndVerifyAsync(
            source,
            InlineConditionAnalyzer.OperationsRule,
            condition,
            InlineConditionCodeFixProvider.ExpandKey);

        Assert.Contains("out var key", outcome.Text);
        Assert.Contains("out var operation", outcome.Text);
        Assert.DoesNotContain("||", outcome.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JsonGuardDeclinesExpansionThatMovesLaterCallerLineNumbers(bool separateMember)
    {
        var source = ReviewedCompoundConditionTests.Json.Replace("class C", "public class C")
            .Replace("const int Success = 0;", """
                const int Success = 0;
                static int Line([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => line;
                public static string Run() => new C().ValidateOperation(new JsonObject { ["key"] = "a", ["operation"] = "b" });
                """)
            .Replace("return key + operation;", separateMember
                ? "return Later() + key + operation;\n}\nstatic int Later() { return Line();"
                : "return Line() + key + operation;");
        var line = source.Split('\n').Select((text, index) => (text, index))
            .Single(item => item.text.Contains("return Line();") || item.text.Contains("return Line() +")).index + 1;

        await Analyzers.For<InlineConditionAnalyzer>()
            .WithSource(source)
            .ExpectOutput(line + "ab")
            .RunAsync();
    }

    [Fact]
    public async Task CancellationFilterRunsBeforeUnwindAndStillSelectsSameCatch()
    {
        var condition = TestSpan.Create("""
            token.IsCancellationRequested && token.CanBeCanceled && error.Data != null &&
                            error is OperationCanceledException or GooglePreSendTransportException
            """);
        var source = $$"""
            using System;
            using System.Threading;
            class GooglePreSendTransportException : Exception { }
            public class C
            {
                static string trace = "";
                static void Apply(Exception failure, CancellationToken token)
                {
                    try
                    {
                        try { throw failure; }
                        finally { trace += "unwind;"; }
                    }
                    catch (Exception error) when ({{condition}})
                    { trace += "cancelled;"; }
                    catch (Exception) { trace += "other;"; }
                }
                public static string Run()
                {
                    foreach (var cancelled in new[] { false, true })
                    foreach (var error in new Exception[] { new OperationCanceledException(), new GooglePreSendTransportException(), new Exception() })
                        Apply(error, new CancellationToken(cancelled));
                    return trace;
                }
            }
            """;

        var outcome = await FixAndVerifyAsync(
            source,
            InlineConditionAnalyzer.ExcessRule,
            condition,
            InlineConditionCodeFixProvider.ExtractKey);

        Assert.Contains("when (TODO_CONDITION(error))", outcome.Text);
    }

    [Fact]
    public async Task AuthenticationPropertyGetterIsReachedOnlyForMatchingType()
    {
        var condition = TestSpan.Create("""
            Trace.Length < 0 || error is TokenResponseException ||
                            error is GoogleApiException { HttpStatusCode: System.Net.HttpStatusCode.Unauthorized } || error.Data == null
            """);
        var source = $$"""
            using System;
            using System.Net;
            class TokenResponseException : Exception { }
            class GoogleApiException : Exception
            {
                readonly int value;
                public GoogleApiException(int value) { this.value = value; }
                public HttpStatusCode HttpStatusCode
                {
                    get { C.Trace += "read;"; if (value < 0) throw new InvalidOperationException(); return (HttpStatusCode)value; }
                }
            }
            public class C
            {
                public static string Trace = "";
                static void ClassifyGoogle(Exception error)
                {
                    if ({{condition}})
                        Trace += "auth;";
                }
                public static string Run()
                {
                    foreach (var error in new Exception[] { new TokenResponseException(), new Exception(),
                        new GoogleApiException(401), new GoogleApiException(403), new GoogleApiException(-1) })
                    {
                        try { ClassifyGoogle(error); }
                        catch (InvalidOperationException) { Trace += "thrown;"; }
                    }
                    return Trace;
                }
            }
            """;

        await FixAndVerifyAsync(
            source,
            InlineConditionAnalyzer.ExcessRule,
            condition,
            InlineConditionCodeFixProvider.ExtractKey);
    }

    [Theory]
    [InlineData("400 or 403 or 404 or 409 or 412 or 422", "BadRequest,Forbidden,NotFound,Conflict,PreconditionFailed,UnprocessableEntity")]
    [InlineData("(422 or 412) or (409 or 404) or (403 or 400)", "BadRequest,Forbidden,NotFound,Conflict,PreconditionFailed,UnprocessableEntity")]
    [InlineData("408 or 429 or 503", "RequestTimeout,TooManyRequests,ServiceUnavailable")]
    [InlineData("not (200 or 204)", "OK,NoContent")]
    public async Task StatusPredicatePreservesEveryStatusGetterExceptionAndFilterTiming(string numericPattern, string members)
    {
        var condition = TestSpan.Create($"(int)e.HttpStatusCode is {numericPattern}");
        var source = """
            using System;
            using System.Net;
            class GoogleApiException : Exception
            {
                readonly int value;
                public GoogleApiException(int value) { this.value = value; }
                public HttpStatusCode HttpStatusCode
                {
                    get { C.Trace += "read;"; if (value < 0) throw new InvalidOperationException(); return (HttpStatusCode)value; }
                }
            }
            public class C
            {
                public static string Trace = "";
                static void Apply(int code)
                {
                    bool MatchesHttpStatusCode() => false;
                    _ = MatchesHttpStatusCode();
                    try
                    {
                        try { throw new GoogleApiException(code); }
                        finally { Trace += "unwind;"; }
                    }
                    catch (GoogleApiException e) when ((int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422)
                    { Trace += "rejected;"; }
                    catch (GoogleApiException) { Trace += "other;"; }
                }
                public static string Run()
                {
                    for (int code = -1; code <= 600; code++) Apply(code);
                    return Trace;
                }
            }
            """
            .Replace("400 or 403 or 404 or 409 or 412 or 422", numericPattern)
            .Mark(condition);

        var outcome = await FixAndVerifyAsync(
            source,
            InlineConditionAnalyzer.OperationsRule,
            condition,
            InlineConditionCodeFixProvider.ExtractKey);

        Assert.Contains("when (MatchesHttpStatusCode2(e))", outcome.Text);
        Assert.DoesNotContain("(int)e.HttpStatusCode is", outcome.Text);
        foreach (var member in members.Split(','))
        {
            Assert.Contains("global::System.Net.HttpStatusCode." + member, outcome.Text);
        }
    }

    private static async Task<TestOutcome> FixAndVerifyAsync(
        string source,
        DiagnosticDescriptor rule,
        TestSpan condition,
        string key)
    {
        return await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(rule, condition)
            .ExpectFixes(rule, condition, key)
            .Fix(rule, key).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }
}
