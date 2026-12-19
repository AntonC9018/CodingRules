using SourceGeneration.Testing;

namespace CodingRules;

internal static class InlineConditionSamples
{
    public static TestSpan JsonGuard { get; } = TestSpan.Create(
        """action["key"] is not JsonValue keyValue || !keyValue.TryGetValue<string>(out var key) || action["operation"] is not JsonValue opValue || !opValue.TryGetValue<string>(out var operation)""");

    public static TestSpan StatusFilter { get; } = TestSpan.Create(
        """(int)e.HttpStatusCode is 400 or 403 or 404 or 409 or 412 or 422""");

    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System;
        using System.Collections.Generic;
        using System.Net;
        using System.Text.Json;
        using System.Text.Json.Nodes;
        using System.Threading;

        // Two or three simple operands are accepted.
        public static class C
        {
            private const int Success = 0;
            private static string trace = "";

            private static int Finish<T>(int exit, string verb, T data)
            {
                if (exit == Success && verb == "profiles" && data is IReadOnlyList<string> profiles) { return profiles.Count; }
                return -1;
            }

            private static string ValidateOperation(JsonObject action)
            {
                if ({{InterpolateDiagnostic(JsonGuard, InlineConditionAnalyzer.OperationsRule)}}) { throw new JsonException("Operation requires string key and operation members."); } return key + operation;
            }

            private static void Apply(Exception failure, CancellationToken token)
            {
                try
                {
                    try { throw failure; }
                    finally { trace += "unwind;"; }
                }
                catch (Exception error) when (token.IsCancellationRequested && error is OperationCanceledException or GooglePreSendTransportException) { trace += "cancelled;"; }
                catch (Exception) { trace += "other;"; }
            }

            private static void ClassifyGoogle(Exception error, CancellationToken cancellation)
            {
                if (cancellation.IsCancellationRequested && error is OperationCanceledException or GooglePreSendTransportException) { trace += "cancelled;"; return; }
                if (error is TokenResponseException || error is GoogleApiException { HttpStatusCode: System.Net.HttpStatusCode.Unauthorized }) { trace += "auth;"; }
            }

            private static void Reject(int status)
            {
                try
                {
                    try { throw new GoogleApiException(status); }
                    finally { trace += "unwind;"; }
                }
                catch (GoogleApiException e) when ({{InterpolateDiagnostic(StatusFilter, InlineConditionAnalyzer.OperationsRule)}}) { trace += "rejected;"; }
                catch (GoogleApiException) { trace += "other;"; }
            }

            public static string Run()
            {
                trace += Finish(0, "profiles", new[] { "one", "two" });
                trace += Finish(1, "profiles", new[] { "one" });
                trace += Finish(0, "other", new[] { "one" });
                trace += Finish(0, "profiles", new object());
                foreach (var json in new[] { "{}", "{\"key\":1}", "{\"key\":\"k\"}", "{\"key\":\"k\",\"operation\":true}", "{\"key\":\"k\",\"operation\":\"remove\"}" })
                {
                    try { trace += ValidateOperation((JsonObject)JsonNode.Parse(json)!); }
                    catch (JsonException) { trace += "invalid;"; }
                }
                foreach (var cancelled in new[] { false, true })
                foreach (var error in new Exception[] { new OperationCanceledException(), new GooglePreSendTransportException(), new Exception(), new TokenResponseException(), new GoogleApiException(401), new GoogleApiException(403) })
                {
                    Apply(error, new CancellationToken(cancelled));
                    ClassifyGoogle(error, new CancellationToken(cancelled));
                }
                for (var code = -1; code <= 600; code++) Reject(code);
                return trace;
            }

            public static void ReadStatus() { trace += "read;"; }
        }

        internal sealed class GooglePreSendTransportException : Exception { }
        internal sealed class TokenResponseException : Exception { }
        internal sealed class GoogleApiException : Exception
        {
            private readonly int status;
            public GoogleApiException(int status) { this.status = status; }
            public HttpStatusCode HttpStatusCode
            {
                get
                {
                    C.ReadStatus();
                    if (status < 0) throw new InvalidOperationException();
                    return (HttpStatusCode)status;
                }
            }
        }
        """);

    public const string Accepted = """
        using System;
        using System.Net;
        using System.Runtime.CompilerServices;
        using System.Text.Json;
        using System.Text.Json.Nodes;

        internal static class Accepted
        {
            public static bool Range(int value) => value >= 0 && value <= 100;
            public static bool Outside(int value) => value is < 0 or > 100;
            public static bool Text(string? value) => value is not null && value.Length > 0;
            public static bool Types(Exception error) => error is OperationCanceledException || error is ArgumentException;
            public static bool Named(HttpStatusCode status) => status is HttpStatusCode.BadRequest
                or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Conflict
                or HttpStatusCode.PreconditionFailed or HttpStatusCode.UnprocessableEntity;

            // Expanding this guard would move an implicit caller-line constant below it.
            public static string CallerLine(JsonObject action)
            {
                if (action["key"] is not JsonValue keyValue || !keyValue.TryGetValue<string>(out var key)
                    || action["operation"] is not JsonValue opValue || !opValue.TryGetValue<string>(out var operation))
                {
                    throw new JsonException("Invalid operation");
                }
                return Line() + key + operation;
            }

            private static int Line([CallerLineNumber] int line = 0) => line;

            // 499 is not a declared HttpStatusCode member, so the numeric set cannot be named.
            public static void UndeclaredStatus()
            {
                try { throw new GoogleApiException(429); }
                catch (GoogleApiException e) when ((int)e.HttpStatusCode is 408 or 429 or 499) { }
            }
        }
        """;
}
