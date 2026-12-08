using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class NestedReturnDecisionCodeFixTests
{
    [Fact]
    public async Task RewritesNestedTernaryInsideLock()
    {
        await Builder()
            .WithLockMethod(
                signature: "string? Find(System.Collections.Generic.Dictionary<string, string> jobs, string id)",
                before: TestCode.Create($$"""
                    return {{InterpolateDiagnostic("jobs.TryGetValue(id, out var job) ? job : null", NestedReturnDecisionAnalyzer.TernaryRule)}};
                    """),
                after: """
                    if (jobs.TryGetValue(id, out var job))
                    {
                        return job;
                    }

                    return null;
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesThrowTernaryInsideLockToGuard()
    {
        await Builder()
            .WithLockMethod(
                signature: "string Report(System.Collections.Generic.Dictionary<string, string> steps, string step)",
                before: TestCode.Create($$"""
                    return {{InterpolateDiagnostic("steps.TryGetValue(step, out var progress)\n    ? progress\n    : throw new System.InvalidOperationException($\"Unknown step '{step}'.\")", NestedReturnDecisionAnalyzer.TernaryRule)}};
                    """),
                after: """
                    if (!steps.TryGetValue(step, out var progress))
                    {
                        throw new System.InvalidOperationException($"Unknown step '{step}'.");
                    }

                    return progress;
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesTrueArmThrowTernaryWithoutNegation()
    {
        await Builder()
            .WithLockMethod(
                signature: "string Start(string? step)",
                before: TestCode.Create($$"""
                    return {{InterpolateDiagnostic("step is null ? throw new System.InvalidOperationException(\"Unknown step.\") : \"started\"", NestedReturnDecisionAnalyzer.TernaryRule)}};
                    """),
                after: """
                    if (step is null)
                    {
                        throw new System.InvalidOperationException("Unknown step.");
                    }

                    return "started";
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesNestedCoalesceInsideIfBlock()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    const string FallbackValue = "fallback";

                    string? Read(string key) => null;

                    string Load(string key, bool valid)
                    {
                        if (!valid)
                        {
                            return {{InterpolateDiagnostic("Read(key) ?? FallbackValue", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                        }

                        return FallbackValue;
                    }
                    """),
                after: """
                    const string FallbackValue = "fallback";

                    string? Read(string key) => null;

                    string Load(string key, bool valid)
                    {
                        if (!valid)
                        {
                            var result = Read(key);
                            if (result is not null)
                            {
                                return result;
                            }

                            return FallbackValue;
                        }

                        return FallbackValue;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesCoalesceThrowInsideLockToGuard()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Read() => null;

                    string Require(bool flag)
                    {
                        lock (new object())
                        {
                            return {{InterpolateDiagnostic("Read() ?? throw new System.InvalidOperationException(\"Missing value.\")", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                        }
                    }
                    """),
                after: """
                    string? Read() => null;

                    string Require(bool flag)
                    {
                        lock (new object())
                        {
                            var result = Read();
                            if (result is null)
                            {
                                throw new System.InvalidOperationException("Missing value.");
                            }

                            return result;
                        }
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesNullableValueCoalesceThrowToGuard()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    int Count(bool flag)
                    {
                        int? stored = null;

                        if (flag)
                        {
                            return {{InterpolateDiagnostic("stored ?? throw new System.InvalidOperationException(\"Missing count.\")", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                        }

                        return 0;
                    }
                    """),
                after: """
                    int Count(bool flag)
                    {
                        int? stored = null;

                        if (flag)
                        {
                            var result = stored;
                            if (!result.HasValue)
                            {
                                throw new System.InvalidOperationException("Missing count.");
                            }

                            return result.Value;
                        }

                        return 0;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesNullableCallInsideCaseArm()
    {
        await Builder()
            .WithCacheSwitch(
                before: TestCode.Create($$"""
                    case Mode.Cached:
                        return {{InterpolateDiagnostic("cache.Get(key)", NestedReturnDecisionAnalyzer.NullableCallRule)}};
                    """),
                after: """
                    case Mode.Cached:
                        {
                            var result = cache.Get(key);
                            if (result is not null)
                            {
                                return result;
                            }

                            return null;
                        }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesBooleanCallInsideCatch()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool ShouldRetry(int attempt) => attempt < 3;

                    bool Retry(int attempt)
                    {
                        try
                        {
                            Work();
                        }
                        catch (System.IO.IOException)
                        {
                            return {{InterpolateDiagnostic("ShouldRetry(attempt)", NestedReturnDecisionAnalyzer.BooleanRule)}};
                        }

                        return false;
                    }

                    void Work() { }
                    """),
                after: """
                    bool ShouldRetry(int attempt) => attempt < 3;

                    bool Retry(int attempt)
                    {
                        try
                        {
                            Work();
                        }
                        catch (System.IO.IOException)
                        {
                            if (ShouldRetry(attempt))
                            {
                                return true;
                            }

                            return false;
                        }

                        return false;
                    }

                    void Work() { }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task WrapsEmbeddedBracelessReturnInBlock()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool CheckReady(System.Collections.Generic.List<int> batch, System.Collections.Generic.List<int> items, bool allValid)
                    {
                        if (batch.Count == 0)
                            return {{InterpolateDiagnostic("items.Count > 0 && allValid", NestedReturnDecisionAnalyzer.BooleanRule)}};
                        return false;
                    }
                    """),
                after: """
                    bool CheckReady(System.Collections.Generic.List<int> batch, System.Collections.Generic.List<int> items, bool allValid)
                    {
                        if (batch.Count == 0)
                        {
                            if (items.Count > 0 && allValid)
                            {
                                return true;
                            }

                            return false;
                        }

                        return false;
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesAllNestedDecisionsInOneBody()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Read() => null;

                    string? Two(bool flag, bool choice)
                    {
                        if (flag)
                        {
                            return {{InterpolateDiagnostic("choice ? \"found\" : null", NestedReturnDecisionAnalyzer.TernaryRule)}};
                        }

                        lock (new object())
                        {
                            return {{InterpolateDiagnostic("Read() ?? \"fallback\"", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                        }
                    }
                    """),
                after: """
                    string? Read() => null;

                    string? Two(bool flag, bool choice)
                    {
                        if (flag)
                        {
                            if (choice)
                            {
                                return "found";
                            }

                            return null;
                        }

                        lock (new object())
                        {
                            var result = Read();
                            if (result is not null)
                            {
                                return result;
                            }

                            return "fallback";
                        }
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task KeepsCommentsAroundNestedReturn()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool Check() => true;

                    bool M(bool flag)
                    {
                        lock (new object())
                        {
                            // Check the remaining case.
                            return {{InterpolateDiagnostic("Check()", NestedReturnDecisionAnalyzer.BooleanRule)}}; // End of decision.
                        }
                    }
                    """),
                after: """
                    bool Check() => true;

                    bool M(bool flag)
                    {
                        lock (new object())
                        {
                            // Check the remaining case.
                            if (Check())
                            {
                                return true;
                            }

                            return false; // End of decision.
                        }
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task IntroducesLocalPerIterationInsideLoop()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Read(string key) => null;

                    string ReadFirst(System.Collections.Generic.List<string> keys)
                    {
                        foreach (var key in keys)
                        {
                            return {{InterpolateDiagnostic("Read(key) ?? \"fallback\"", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                        }

                        return "fallback";
                    }
                    """),
                after: """
                    string? Read(string key) => null;

                    string ReadFirst(System.Collections.Generic.List<string> keys)
                    {
                        foreach (var key in keys)
                        {
                            var result = Read(key);
                            if (result is not null)
                            {
                                return result;
                            }

                            return "fallback";
                        }

                        return "fallback";
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task AvoidsNameClashWithLaterOuterDeclaration()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Read() => null;

                    string Load(bool flag)
                    {
                        if (flag)
                        {
                            return {{InterpolateDiagnostic("Read() ?? \"fallback\"", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                        }

                        var result = "saved";
                        return result;
                    }
                    """),
                after: """
                    string? Read() => null;

                    string Load(bool flag)
                    {
                        if (flag)
                        {
                            var result1 = Read();
                            if (result1 is not null)
                            {
                                return result1;
                            }

                            return "fallback";
                        }

                        var result = "saved";
                        return result;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task KeepsCommentAfterReturnKeyword()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    bool Check() => true;

                    bool M(bool flag)
                    {
                        lock (new object())
                        {
                            return /* decision */ {{InterpolateDiagnostic("Check()", NestedReturnDecisionAnalyzer.BooleanRule)}}; // End of decision.
                        }
                    }
                    """),
                after: """
                    bool Check() => true;

                    bool M(bool flag)
                    {
                        lock (new object())
                        {
                            /* decision */
                            if (Check())
                            {
                                return true;
                            }

                            return false; // End of decision.
                        }
                    }
                    """,
                nullable: false)
            .RunAsync();
    }

    [Fact]
    public async Task ScopesGeneratedLocalAwayFromSiblingSectionLocal()
    {
        await Builder()
            .WithCacheSwitch(
                before: TestCode.Create($$"""
                    case Mode.Cached:
                        return {{InterpolateDiagnostic("cache.Get(key)", NestedReturnDecisionAnalyzer.NullableCallRule)}};
                    case Mode.Live:
                        var result = cache.Get(key);
                        return result;
                    """),
                after: """
                    case Mode.Cached:
                        {
                            var result1 = cache.Get(key);
                            if (result1 is not null)
                            {
                                return result1;
                            }

                            return null;
                        }

                    case Mode.Live:
                        var result = cache.Get(key);
                        return result;
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task FixAllWrapsGeneratedLocalsInSiblingSections()
    {
        await Builder()
            .WithCacheSwitch(
                before: TestCode.Create($$"""
                    case Mode.Cached:
                        return {{InterpolateDiagnostic("cache.Get(key)", NestedReturnDecisionAnalyzer.NullableCallRule)}};
                    case Mode.Live:
                        return {{InterpolateDiagnostic("cache.Get(otherKey)", NestedReturnDecisionAnalyzer.NullableCallRule)}};
                    """),
                after: """
                    case Mode.Cached:
                        {
                            var result = cache.Get(key);
                            if (result is not null)
                            {
                                return result;
                            }

                            return null;
                        }

                    case Mode.Live:
                        {
                            var result = cache.Get(otherKey);
                            if (result is not null)
                            {
                                return result;
                            }

                            return null;
                        }
                    """,
                parameters: "Cache cache, Mode mode, string key, string otherKey")
            .RunAsync();
    }

    [Fact]
    public async Task RewritesConditionalAccessCallInsideIfBlock()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    string? Load(Source? source, bool ready)
                    {
                        if (ready)
                        {
                            return {{InterpolateDiagnostic("source?.Read()", NestedReturnDecisionAnalyzer.NullableCallRule)}};
                        }

                        return "default";
                    }
                    """),
                after: """
                    string? Load(Source? source, bool ready)
                    {
                        if (ready)
                        {
                            var result = source?.Read();
                            if (result is not null)
                            {
                                return result;
                            }

                            return null;
                        }

                        return "default";
                    }
                    """,
                preamble: """
                    class Source
                    {
                        public string? Read() => null;
                    }
                    """)
            .RunAsync();
    }

    [Fact]
    public async Task RewritesNestedDecisionsInsideNestedFunctionsAndAccessors()
    {
        await Builder()
            .WithClassMembers(
                before: TestCode.Create($$"""
                    private string? _stored;

                    string? Outer()
                    {
                        string Local()
                        {
                            if (_stored is null)
                            {
                                return {{InterpolateDiagnostic("_stored ?? \"fallback\"", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                            }

                            return _stored;
                        }

                        System.Func<string?> callback = () =>
                        {
                            if (_stored is null)
                            {
                                return {{InterpolateDiagnostic("_stored ?? \"fallback\"", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                            }

                            return _stored;
                        };

                        _ = callback();
                        return Local();
                    }

                    string? Stored
                    {
                        get
                        {
                            if (_stored is null)
                            {
                                return {{InterpolateDiagnostic("_stored ?? \"fallback\"", NestedReturnDecisionAnalyzer.CoalesceRule)}};
                            }

                            return _stored;
                        }
                    }
                    """),
                after: """
                    private string? _stored;

                    string? Outer()
                    {
                        string Local()
                        {
                            if (_stored is null)
                            {
                                var result = _stored;
                                if (result is not null)
                                {
                                    return result;
                                }

                                return "fallback";
                            }

                            return _stored;
                        }

                        System.Func<string?> callback = () =>
                        {
                            if (_stored is null)
                            {
                                var result = _stored;
                                if (result is not null)
                                {
                                    return result;
                                }

                                return "fallback";
                            }

                            return _stored;
                        };

                        _ = callback();
                        return Local();
                    }

                    string? Stored
                    {
                        get
                        {
                            if (_stored is null)
                            {
                                var result = _stored;
                                if (result is not null)
                                {
                                    return result;
                                }

                                return "fallback";
                            }

                            return _stored;
                        }
                    }
                    """)
            .RunAsync();
    }

    private static CodeFixTestBuilder<
        NestedReturnDecisionAnalyzer,
        NestedReturnDecisionCodeFixProvider,
        DefaultVerifier> Builder()
    {
        return Fixes.For<NestedReturnDecisionAnalyzer, NestedReturnDecisionCodeFixProvider>(Projects.CSharp12);
    }
}
