using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReviewedCompoundConditionTests
{
    private const string Declarations = """
        using System;
        using System.Collections.Generic;
        using System.Net;
        using System.Text.Json;
        using System.Text.Json.Nodes;
        using System.Threading;
        class GooglePreSendTransportException : Exception { }
        class TokenResponseException : Exception { }
        class GoogleApiException : Exception { public HttpStatusCode HttpStatusCode { get; set; } }
        class C
        {
        const int Success = 0;
        """;

    internal const string JsonCondition = """
        action["key"] is not JsonValue keyValue ||
                !keyValue.TryGetValue<string>(out var key) ||
                action["operation"] is not JsonValue opValue ||
                !opValue.TryGetValue<string>(out var operation)
        """;

    private const string StatusCondition = "(int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422";

    public static string Config => Declarations + """
        int Finish<T>(int exit, string verb, T data)
        {
            if (exit == Success && verb == "profiles" && data is IReadOnlyList<string> profiles)
            {
                return profiles.Count;
            }
            return -1;
        }
        }
        """;

    public static string Json => Declarations + """
        string ValidateOperation(JsonObject action)
        {
            if (action["key"] is not JsonValue keyValue ||
                !keyValue.TryGetValue<string>(out var key) ||
                action["operation"] is not JsonValue opValue ||
                !opValue.TryGetValue<string>(out var operation))
            {
                throw new JsonException("Operation requires string key and operation members.");
            }
            return key + operation;
        }
        }
        """;

    public static string Cancellation => Declarations + """
        void Apply(CancellationToken token)
        {
            try { throw new Exception(); }
            catch (Exception error) when (token.IsCancellationRequested &&
                error is OperationCanceledException or GooglePreSendTransportException) { }
        }
        }
        """;

    public static string Authentication => Declarations + """
        void ClassifyGoogle(Exception error)
        {
            if (error is TokenResponseException ||
                error is GoogleApiException { HttpStatusCode: System.Net.HttpStatusCode.Unauthorized }) { }
        }
        }
        """;

    public static string Status => Declarations + """
        void Apply()
        {
            try { throw new GoogleApiException(); }
            catch (GoogleApiException e) when ((int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422) { }
        }
        }
        """;

    [Theory]
    [InlineData("config", null)]
    [InlineData("json", "CR0203")]
    [InlineData("cancellation", null)]
    [InlineData("authentication", null)]
    [InlineData("status", "CR0203")]
    public async Task ExistingFamiliesFixPinnedExamples(string example, string? expected)
    {
        var source = example switch
        {
            "config" => Config,
            "json" => Json,
            "cancellation" => Cancellation,
            "authentication" => Authentication,
            _ => Status,
        };

        if (expected is null)
        {
            await Analyze(source).RunAsync();
            return;
        }

        var (condition, key) = example == "json"
            ? (TestSpan.Create(JsonCondition), InlineConditionCodeFixProvider.ExpandKey)
            : (TestSpan.Create(StatusCondition), InlineConditionCodeFixProvider.ExtractKey);

        await Fixes.InlineConditions()
            .WithSource(source.Mark(condition))
            .ExpectCompiles()
            .ExpectDiagnostic(expected, condition)
            .ExpectFixes(expected, condition, key)
            .Fix(expected, key).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task NegatedGuardLeavesAreTestedInPlace()
    {
        var condition = TestSpan.Create(JsonCondition);
        var outcome = await Fixes.InlineConditions()
            .WithSource(Json.Mark(condition))
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                condition,
                InlineConditionCodeFixProvider.ExpandKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("""
                    if (!keyValue.TryGetValue<string>(out var key))
                    {
            """, outcome.Text);
        Assert.Contains("if (!opValue.TryGetValue<string>(out var operation))", outcome.Text);
        Assert.DoesNotContain("TODO_VARIABLE", outcome.Text);
    }

    [Theory]
    [InlineData("error is TokenResponseException || error is GooglePreSendTransportException")]
    [InlineData("code is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.UnprocessableEntity")]
    [InlineData("value >= 0 && value <= 100")]
    [InlineData("value is < 0 or > 100")]
    [InlineData("text is not null && text.Length > 0")]
    [InlineData("error is GoogleApiException { HttpStatusCode: HttpStatusCode.Unauthorized }")]
    public async Task AcceptedSameValueInvariantsAndNamedPatternsStayAllowed(string condition)
    {
        var source = Declarations
            + "void Accepted(Exception error, HttpStatusCode code, int value, string? text) { if (" + condition + ") { } } }";
        await Analyze(source).RunAsync();
    }

    [Theory]
    [InlineData("400 or 403 or 404 or 409 or 412")]
    [InlineData("400 or 403 or 404 or 409 or 412 or 422 or 429")]
    [InlineData("408 or 429 or 503")]
    [InlineData("not (400 or 403 or 404 or 409 or 412 or 422)")]
    [InlineData("404")]
    [InlineData("300 or 404")]
    public async Task AnyStatusSetOfDeclaredMembersIsNamed(string pattern)
    {
        var condition = TestSpan.Create($"(int)e.HttpStatusCode is {pattern}");
        var source = Status.Replace("400 or 403 or 404 or 409 or 412 or 422", pattern).Mark(condition);
        var outcome = await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("when (MatchesHttpStatusCode(e))", outcome.Text);
        Assert.DoesNotContain("(int)e.HttpStatusCode", outcome.Text);
    }

    [Fact]
    public async Task SourceEnumWithOtherUnderlyingTypeIsNamed()
    {
        var condition = TestSpan.Create("(byte)e.Outcome is 4 or 7");
        var source = Status
            .Replace("class C", "enum Outcome : byte { Rejected = 4, Retried = 7 } class E : Exception { public Outcome Outcome; } class C")
            .Replace("catch (GoogleApiException e) when ((int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422)",
                $"catch (E e) when ({condition})")
            .Replace("throw new GoogleApiException();", "throw new E();");

        var outcome = await Fixes.InlineConditions()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, condition)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                condition,
                InlineConditionCodeFixProvider.ExtractKey)
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).On(condition)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Contains("global::Outcome.Rejected or global::Outcome.Retried", outcome.Text);
    }

    [Theory]
    [InlineData("400 or 403 or 404 or 409 or 412 or 412")]
    [InlineData("400 or 499")]
    [InlineData("> 399 and < 500")]
    public async Task DuplicateUndeclaredOrRangeStatusesRemainForAgentReview(string pattern)
    {
        var source = Status.Replace("400 or 403 or 404 or 409 or 412 or 422", pattern);
        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task NarrowingCastIsNotNamed()
    {
        var source = Status.Replace("(int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422", "(short)e.HttpStatusCode is 400 or 404");
        await Analyze(source).RunAsync();
    }

    [Theory]
    [InlineData("status")]
    [InlineData("json")]
    [InlineData("authentication")]
    public async Task GeneratedExamplesAreExcluded(string example)
    {
        var source = example switch { "json" => Json, "authentication" => Authentication, _ => Status };

        await Analyze("// <auto-generated/>\n" + source).RunAsync();
        await Analyzers.For<InlineConditionAnalyzer>().WithSource("/Generated.g.cs", source).RunAsync();
        await Analyze(source.Replace("class C", "[System.CodeDom.Compiler.GeneratedCode(\"test\", \"1\")] class C")).RunAsync();
    }

    [Theory]
    [InlineData("400 or /* retain policy note */ 403 or 404 or 409 or 412 or 422")]
    public async Task StatusCommentsAreNotMoved(string pattern)
    {
        var source = Status.Replace("400 or 403 or 404 or 409 or 412 or 422", pattern);
        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task UnresolvedOrNonFrameworkStatusTypesAreNotGuessed()
    {
        await Analyze(Status.Replace("public HttpStatusCode HttpStatusCode", "public int HttpStatusCode")).RunAsync();

        var fake = Status.Replace("class C", "enum Lookalike { Zero } class C")
            .Replace("public HttpStatusCode HttpStatusCode", "public Lookalike HttpStatusCode");
        await Analyze(fake).RunAsync();
    }

    [Fact]
    public async Task ThrowGuardWithImplicitCallerInformationRemainsManual()
    {
        var source = Json.Replace("const int Success = 0;", """
            const int Success = 0;
            static JsonException Failure([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => new JsonException(line.ToString());
            """).Replace("new JsonException(\"Operation requires string key and operation members.\")", "Failure()");
        await Analyze(source).RunAsync();
    }

    [Fact]
    public async Task SharedPackageFixturesOfferValidatedActionsAtEveryFinding()
    {
        var source = ConsumerFixture.Read("ReviewedConditions", "Findings.cs");
        var json = TestSpan.Create("""action["key"] is not JsonValue keyValue || !keyValue.TryGetValue<string>(out var key) || action["operation"] is not JsonValue opValue || !opValue.TryGetValue<string>(out var operation)""");
        var status = TestSpan.Create(StatusCondition);
        var test = Fixes.InlineConditions()
            .WithSource(source.Mark(json).Mark(status))
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, json)
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, status)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                json,
                InlineConditionCodeFixProvider.ExpandKey)
            .ExpectFixes(
                InlineConditionAnalyzer.OperationsRule,
                status,
                InlineConditionCodeFixProvider.ExtractKey);

        await test
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExpandKey).On(json)
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, status)
            .ExpectSameOutput()
            .RunAsync();

        await test
            .Fix(InlineConditionAnalyzer.OperationsRule, InlineConditionCodeFixProvider.ExtractKey).On(status)
            .ExpectCompiles()
            .ExpectDiagnostic(InlineConditionAnalyzer.OperationsRule, json)
            .ExpectSameOutput()
            .RunAsync();
    }

    private static AnalyzerTestBuilder<InlineConditionAnalyzer, DefaultVerifier> Analyze(string source)
    {
        return Analyzers.For<InlineConditionAnalyzer>().WithSource(source);
    }
}
