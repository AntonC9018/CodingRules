using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class PolicyRefinementTests
{
    private static readonly RoslynTestProject NamedArgumentsProject =
        Projects.Preview.WithReference(typeof(AllowPositionalArgumentsAttribute).Assembly);

    [Theory]
    [InlineData("Equals", 0)]
    [InlineData("Equals1", 0)]
    [InlineData("Equals42", 0)]
    [InlineData("EqualsIgnoreCase", 1)]
    [InlineData("Equals1Extra", 1)]
    public async Task EqualityNamesAreExact(string name, int count)
    {
        var arguments = TestSpan.Create("(\"a\",\"b\")");
        var call = count == 1 ? $"{name}{arguments}" : $"{name}(\"a\",\"b\")";
        var test = Analyzers.For<NamedArgumentAnalyzer>(NamedArgumentsProject)
            .WithSource($"class C {{ static bool {name}(string left,string right) => left==right; static bool M() => {call}; }}");
        if (count == 1)
        {
            test = test.ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments);
        }

        await test.RunAsync();
    }

    [Fact]
    public async Task AssemblyRegistrationUsesExactDeclarationId()
    {
        var arguments = TestSpan.Create("(1,2)");

        await Analyzers.For<NamedArgumentAnalyzer>(NamedArgumentsProject)
            .WithSource($$"""
                [assembly: CodingRules.AllowExternalPositionalArguments(assemblyName: "TestProject", declarationId: "M:C.Compare(System.Int32,System.Int32)~System.Boolean")]
                class C
                {
                    static bool Compare(int left, int right) => left == right;
                    static bool Other(int left, int right) => left == right;
                    static void M() { Compare(1, 2); Other{{arguments}}; }
                }
                """)
            .ExpectDiagnostic(NamedArgumentAnalyzer.Rule, arguments)
            .RunAsync();
    }

    [Theory]
    [InlineData("(int)pid", 0)]
    [InlineData("System.TimeSpan.FromSeconds(2)", 0)]
    [InlineData("System.TimeSpan.FromSeconds(pid * 2)", 0)]
    [InlineData("System.TimeSpan.FromSeconds(System.Math.Abs(pid))", 1)]
    public async Task CastsAndArithmeticInputsAreAcceptedButNestedCallsNeedNaming(string value, int count)
    {
        var argument = TestSpan.Create(value);
        var expression = count == 1 ? argument.ToString() : value;
        var test = Analyzers.For<StatementOperationAnalyzer>(Projects.Preview)
            .WithSource($"class C {{ static void Use(object value) {{ }} static void M(long pid) {{ Use({expression}); }} }}");
        if (count == 1)
        {
            test = test.ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, argument);
        }

        await test.RunAsync();
    }

    [Fact]
    public async Task ArgumentNamesDriveHelpersAndCopiesAreNotRepeated()
    {
        var argument = TestSpan.Create("System.IO.Path.GetDirectoryName(\"folder/file\")!");
        var outcome = await Fixes.StatementOperations()
            .WithSource($$"""
                class C
                {
                    static string Use(string directory) => directory;
                    public static string Run() => Use({{argument}});
                }
                """)
            .ExpectDiagnostic(StatementOperationAnalyzer.NestedRule, argument)
            .Fix(StatementOperationAnalyzer.NestedRule, StatementOperationCodeFixProvider.ExtractKey).On(argument)
            .ExpectSameOutput()
            .RunAsync();

        Assert.True(outcome.Text.Contains("TODO_CALCULATION"), outcome.Text);
        Assert.DoesNotContain("operationValue", outcome.Text);
    }

    [Fact]
    public async Task BracesAndCastSpaceSurviveSavedSource()
    {
        var returnToken = TestSpan.Create("return");
        var closeParen = TestSpan.Create(")");
        var outcome = await Fixes.For<BracesAndCastSpacingAnalyzer, BracesAndCastSpacingCodeFixProvider>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    public static string Run()
                    {
                        long pid = 2;
                        if (pid > 0)
                            {{returnToken}} ((int{{closeParen}}pid).ToString();
                        return "zero";
                    }
                }
                """)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.BracesRule, returnToken)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.CastRule, closeParen)
            .Fix(BracesAndCastSpacingAnalyzer.BracesRule).On(returnToken)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.CastRule)
            .Fix(BracesAndCastSpacingAnalyzer.CastRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("(int) pid", outcome.Text);
    }

    [Fact]
    public async Task ExplicitCollectionRuleKeepsSharedGenericMembers()
    {
        var count = TestSpan.Create("Count");
        var isSynchronized = TestSpan.Create("IsSynchronized");
        var syncRoot = TestSpan.Create("SyncRoot");
        var copyTo = TestSpan.Create("CopyTo");
        const string template = """
            using System.Collections;
            using System.Collections.Generic;
            class C : IEnumerable<int>, ICollection
            {
                public int Count => 0;
                public bool IsSynchronized => false;
                public object SyncRoot => this;
                public void CopyTo(System.Array a, int i) { }
                public IEnumerator<int> GetEnumerator() => throw new System.NotSupportedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }
            """;

        await Analyzers.For<ExplicitCollectionImplementationAnalyzer>(Projects.Preview)
            .WithSource(template.Mark(count).Mark(isSynchronized).Mark(syncRoot).Mark(copyTo))
            .ExpectDiagnostic(ExplicitCollectionImplementationAnalyzer.Rule, count)
            .ExpectDiagnostic(ExplicitCollectionImplementationAnalyzer.Rule, isSynchronized)
            .ExpectDiagnostic(ExplicitCollectionImplementationAnalyzer.Rule, syncRoot)
            .ExpectDiagnostic(ExplicitCollectionImplementationAnalyzer.Rule, copyTo)
            .RunAsync();

        var explicitSource = template
            .Replace("public int Count", "int ICollection.Count")
            .Replace("public bool IsSynchronized", "bool ICollection.IsSynchronized")
            .Replace("public object SyncRoot", "object ICollection.SyncRoot")
            .Replace("public void CopyTo", "void ICollection.CopyTo");
        await Analyzers.For<ExplicitCollectionImplementationAnalyzer>(Projects.Preview)
            .WithSource(explicitSource)
            .RunAsync();
    }

    [Fact]
    public async Task FormattingFixesDoNotChangeObservedCallerInformation()
    {
        var log = TestSpan.Create("Log");
        var closeParen = TestSpan.Create(")");

        await Fixes.For<BracesAndCastSpacingAnalyzer, BracesAndCastSpacingCodeFixProvider>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    static void Log(int value, [System.Runtime.CompilerServices.CallerArgumentExpression("value")] string expression = "") { }
                    static void M(long pid) { if (pid > 0) {{log}}((int{{closeParen}}pid); }
                }
                """)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.BracesRule, log)
            .ExpectDiagnostic(BracesAndCastSpacingAnalyzer.CastRule, closeParen)
            .ExpectNoFix(BracesAndCastSpacingAnalyzer.BracesRule, log)
            .ExpectNoFix(BracesAndCastSpacingAnalyzer.CastRule, closeParen)
            .RunAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("(string) ")]
    public async Task ExceptionFixPreservesMessageAndExposesCapturedValues(string prefix)
    {
        var message = TestSpan.Create("$\"Unknown preliminary field {field}: {count:D2}\"");
        var outcome = await Fixes.For<ExceptionContextAnalyzer, ExceptionContextCodeFixProvider>(Projects.Preview)
            .WithAdditionalAnalyzers(new StatementOperationAnalyzer())
            .WithSource($$"""
                class C
                {
                    public static string Run()
                    {
                        string field = "teacher";
                        int count = 3;
                        try { throw new System.NotSupportedException({{prefix}}{{message}}); }
                        catch (System.NotSupportedException error)
                        {
                            var property = error.GetType().GetProperty("Field");
                            return error.Message + ":" + (property?.GetValue(error) ?? field);
                        }
                    }
                }
                """)
            .ExpectDiagnostic(ExceptionContextAnalyzer.Rule, message)
            .ExpectFixes(ExceptionContextAnalyzer.Rule, message, nameof(ExceptionContextCodeFixProvider))
            .Fix(ExceptionContextAnalyzer.Rule, nameof(ExceptionContextCodeFixProvider)).On(message)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("UnknownPreliminaryFieldException", outcome.Text);
        Assert.Contains("public string Field", outcome.Text);
        Assert.Contains("public int Count", outcome.Text);
    }

    [Fact]
    public async Task NullableAndRepeatedExceptionContextKeepsFormattingAndCatchContract()
    {
        var message = TestSpan.Create("$\"Missing {value,5}: '{value}'\"");
        var outcome = await Fixes.For<ExceptionContextAnalyzer, ExceptionContextCodeFixProvider>(Projects.Preview)
            .WithSource($$"""
                class C
                {
                    public static string Run()
                    {
                        string? value = null;
                        try { throw new System.InvalidOperationException({{message}}); }
                        catch (System.InvalidOperationException error) { return error.Message; }
                    }
                }
                """)
            .ExpectDiagnostic(ExceptionContextAnalyzer.Rule, message)
            .Fix(ExceptionContextAnalyzer.Rule, nameof(ExceptionContextCodeFixProvider)).On(message)
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("public string? Value", outcome.Text);
        Assert.DoesNotContain("context2", outcome.Text);
    }

    [Fact]
    public async Task SideEffectingExceptionHoleRemainsManual()
    {
        var message = TestSpan.Create("$\"Value {Next()}\"");

        await Fixes.For<ExceptionContextAnalyzer, ExceptionContextCodeFixProvider>(Projects.Preview)
            .WithAdditionalAnalyzers(new StatementOperationAnalyzer())
            .WithSource($$"""
                class C
                {
                    static int Next() => 1;
                    static void M() { throw new System.Exception({{message}}); }
                }
                """)
            .ExpectDiagnostic(ExceptionContextAnalyzer.Rule, message)
            .ExpectNoFix(ExceptionContextAnalyzer.Rule, message)
            .RunAsync();
    }
}
