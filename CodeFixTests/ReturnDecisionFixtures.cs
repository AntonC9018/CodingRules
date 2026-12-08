using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;

namespace CodingRules;

internal static class ReturnDecisionFixtures
{
    private const string CacheModePreamble = """
        enum Mode
        {
            Cached,
            Live,
        }

        class Entry { }

        class Cache
        {
            public Entry? Get(string key) => null;
        }
        """;

    /// <summary>Wraps <paramref name="before"/> and <paramref name="after"/> as members of <c>class C</c>.</summary>
    public static CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> WithClassMembers<TAnalyzer, TCodeFix>(
        this CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> builder,
        TestCode before,
        string after,
        bool nullable = true,
        string? preamble = null)
        where TAnalyzer : DiagnosticAnalyzer, new()
        where TCodeFix : CodeFixProvider, new()
    {
        var afterCode = TestCode.Create(after);
        var wrappedBefore = WrapClassMembers(members: before, nullable: nullable, preamble: preamble);
        var wrappedAfter = WrapClassMembers(members: afterCode, nullable: nullable, preamble: preamble).Source;
        return builder
            .WithSource(wrappedBefore)
            .WithFixedCode(wrappedAfter);
    }

    /// <summary>Wraps <paramref name="before"/> and <paramref name="after"/> inside a <c>lock (_gate)</c> method on <c>class C</c>.</summary>
    public static CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> WithLockMethod<TAnalyzer, TCodeFix>(
        this CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> builder,
        string signature,
        TestCode before,
        string after,
        bool nullable = true)
        where TAnalyzer : DiagnosticAnalyzer, new()
        where TCodeFix : CodeFixProvider, new()
    {
        var afterCode = TestCode.Create(after);
        var wrappedBefore = WrapLockMethod(signature: signature, body: before);
        var wrappedAfter = WrapLockMethod(signature: signature, body: afterCode).Source;
        return builder.WithClassMembers(
            before: wrappedBefore,
            after: wrappedAfter,
            nullable: nullable);
    }

    /// <summary>Wraps switch sections in the <c>Mode</c>/<c>Entry</c>/<c>Cache</c> switch fixture.</summary>
    public static CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> WithCacheSwitch<TAnalyzer, TCodeFix>(
        this CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> builder,
        TestCode before,
        string after,
        string parameters = "Cache cache, Mode mode, string key")
        where TAnalyzer : DiagnosticAnalyzer, new()
        where TCodeFix : CodeFixProvider, new()
    {
        var afterCode = TestCode.Create(after);
        var wrappedBefore = WrapCacheSwitch(parameters: parameters, sections: before);
        var wrappedAfter = WrapCacheSwitch(parameters: parameters, sections: afterCode).Source;
        return builder.WithClassMembers(
            before: wrappedBefore,
            after: wrappedAfter,
            nullable: true,
            preamble: CacheModePreamble);
    }

    private static TestCode WrapClassMembers(TestCode members, bool nullable, string? preamble)
    {
        var indented = members.Indent(4);
        var wrapped = TestCode.Create($$"""
            class C
            {
            {{indented}}
            }
            """);
        if (preamble is not null)
        {
            wrapped = TestCode.Create($$"""
                {{preamble}}

                {{wrapped}}
                """);
        }

        if (nullable)
        {
            wrapped = TestCode.Create($$"""
                #nullable enable
                {{wrapped}}
                """);
        }

        return wrapped;
    }

    private static TestCode WrapLockMethod(string signature, TestCode body)
    {
        var indented = body.Indent(8);
        return TestCode.Create($$"""
            private readonly object _gate = new object();

            {{signature}}
            {
                lock (_gate)
                {
            {{indented}}
                }
            }
            """);
    }

    private static TestCode WrapCacheSwitch(string parameters, TestCode sections)
    {
        var indented = sections.Indent(8);
        return TestCode.Create($$"""
            Entry? Read({{parameters}})
            {
                switch (mode)
                {
            {{indented}}
                }

                return null;
            }
            """);
    }
}
