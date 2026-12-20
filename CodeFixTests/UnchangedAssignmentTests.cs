using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class UnchangedAssignmentTests
{
    [Fact]
    public async Task SharedA13FixturePreservesReflectionAccessorsAndAcceptedSetterEffects()
    {
        var test = UnchangedAssignments()
            .WithSource(ConsumerFixture.Read("UnchangedAssignment", "Consumer.cs"))
            .ExpectOutput("null|reflected|old|old|old|2|1|2|property|getter|setter|4|2|1");

        test = Enumerable.Range(0, 6).Aggregate(
            test,
            (chain, _) => chain.ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, severity: DiagnosticSeverity.Warning));

        var outcome = await test
            .Fix(UnchangedAssignmentAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Equal(ExpectedSource.Read("UnchangedAssignment"), outcome.Text);
    }

    [Theory]
    [InlineData("current is null ? null : Next(current)")]
    [InlineData("current is not null ? Next(current) : null")]
    [InlineData("current == null ? null : Next(current)")]
    [InlineData("null != current ? Next(current) : null")]
    [InlineData("flag ? current : Next(current)")]
    [InlineData("flag ? Next(current) : current")]
    [InlineData("flag ? (current) : Next(current)")]
    public async Task PreservesBothOrientationsNullsAndReachedCalls(string expression)
    {
        var span = TestSpan.Create($"current = {expression}");
        var source = $$"""
            using System.Collections.Generic;
            public static class C
            {
                static readonly List<string> trace = new();
                static object? Next(object? value) { trace.Add(value?.ToString() ?? "null"); return "next"; }
                static string Update(object? current, bool flag)
                {
                    current = {{expression}};
                    return current?.ToString() ?? "null";
                }
                public static string Run()
                {
                    trace.Clear();
                    var result = string.Join("/", Update(null, true), Update("old", true), Update(null, false), Update("old", false));
                    return string.Join("|", result, string.Join(",", trace));
                }
            }
            """.Mark(span);

        await UnchangedAssignments()
            .WithSource(source)
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span)
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("current = flag ? current : next;", "int current, int next, bool flag", true)]
    [InlineData("current = flag ? next : current;", "int current, int next, bool flag", true)]
    [InlineData("current = flag ? other : next;", "int current, int other, int next, bool flag", false)]
    [InlineData("current = current == next ? next : 1;", "int current, int next", false)]
    [InlineData("current = flag ? null : next;", "object? current, object? next, bool flag", false)]
    [InlineData("current = current is null ? next : null;", "object? current, object? next", false)]
    [InlineData("current = flag ? current : next;", "ref int current, int next, bool flag", false)]
    [InlineData("current = flag ? current : next;", "dynamic current, dynamic next, bool flag", false)]
    [InlineData("current = flag ? current : next;", "int current, int next, dynamic flag", false)]
    public async Task ReportsOnlyProvenStorageIdentity(string statement, string parameters, bool reported)
    {
        var source = $"class C {{ void M({parameters}) {{ {statement} }} }}";
        if (!reported)
        {
            await UnchangedAssignments()
                .WithSource(source)
                .ExpectCompiles()
                .ExpectNoDiagnostics()
                .RunAsync();
            return;
        }

        var span = TestSpan.Create(statement.TrimEnd(';'));
        await UnchangedAssignments()
            .WithSource(source.Mark(span))
            .ExpectCompiles()
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span)
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task LeavesEffectfulTargetsAndRefAliases()
    {
        await UnchangedAssignments()
            .WithSource("""
                class C
                {
                    volatile int field;
                    int ordinary;
                    static int shared;
                    int Property { get; set; }
                    int this[int index] { get => ordinary; set => ordinary = value; }
                    C Receiver() => this;
                    int Index() => 0;
                    void M(bool flag, int next, int[] array, C other)
                    {
                        Property = flag ? Property : next;
                        this[Index()] = flag ? this[Index()] : next;
                        array[Index()] = flag ? array[Index()] : next;
                        Receiver().ordinary = flag ? Receiver().ordinary : next;
                        other.ordinary = flag ? other.ordinary : next;
                        field = flag ? field : next;
                        shared = flag ? shared : next;
                        ref int alias = ref ordinary;
                        alias = flag ? alias : next;
                    }
                }
                struct S { int field; void M(bool flag) { field = flag ? field : 1; } }
                """)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Fact]
    public async Task LeavesOverloadedNullEqualityAndUnprovedEquivalentValues()
    {
        await UnchangedAssignments()
            .WithSource("""
                class C
                {
                    public static bool operator ==(C? a, C? b) => true;
                    public static bool operator !=(C? a, C? b) => false;
                    public override bool Equals(object? obj) => false;
                    public override int GetHashCode() => 0;
                    void M(C? current, C? next, bool flag)
                    {
                        current = current == null ? null : next;
                        current = current != null ? next : null;
                        current = flag ? Identity(current) : next;
                    }
                    static C? Identity(C? value) => value;
                }
                """)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("return current = flag ? current : Next();")]
    [InlineData("current = flag ? current : Next(); return current;")]
    public async Task KeepsConditionMutationBranchMutationAndExceptions(string body)
    {
        var span = TestSpan.Create("current = flag ? current : Next()");
        var source = $$"""
            using System;
            using System.Collections.Generic;
            public class C
            {
                int current;
                bool flag;
                readonly List<string> trace = new();
                int Next() { trace.Add("next"); current = 20; if (flag) throw new Exception(); return 7; }
                int Update() { {{body}} }
                bool Decide() { trace.Add("condition"); current = 42; return flag; }
                public static string Run()
                {
                    var c = new C();
                    var results = new List<int>();
                    foreach (var flag in new[] { true, false })
                    {
                        c.flag = flag;
                        results.Add(c.Update());
                        c.current = c.Decide() ? c.current : c.Next();
                        results.Add(c.current);
                    }
                    try { c.flag = true; c.current = c.flag ? c.Next() : c.current; }
                    catch (Exception) { c.trace.Add("caught"); }
                    return string.Join(",", results) + "|" + string.Join(",", c.trace) + "|" + c.current;
                }
            }
            """.Mark(span);

        // Access through c is intentionally not a stable target; Update alone is fixed.
        await UnchangedAssignments()
            .WithSource(source)
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span)
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("int Property => current = flag ? current : Next();")]
    [InlineData("int Property { get => current = flag ? current : Next(); }")]
    [InlineData("int Property { set => current = value == 0 ? current : value; }")]
    [InlineData("int Property { init => current = value == 0 ? current : value; }")]
    [InlineData("int this[int index] => current = index == 0 ? current : Next();")]
    [InlineData("int Method() => current = flag ? current : Next();")]
    [InlineData("void Method() => current = flag ? current : Next();")]
    [InlineData("int Method() { int Local() => current = flag ? current : Next(); return Local(); }")]
    public async Task ExpandsArrowHostsWithNecessaryReturns(string member)
    {
        var outcome = await UnchangedAssignments()
            .WithSource("class C { int current; bool flag = true; int Next() => 7; " + member + " }")
            .ExpectCompiles()
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule)
            .Fix(UnchangedAssignmentAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        var root = await outcome.Document.GetSyntaxRootAsync();
        Assert.DoesNotContain(
            root!.DescendantNodes().OfType<ArrowExpressionClauseSyntax>(),
            arrow => arrow.Expression is AssignmentExpressionSyntax);
    }

    [Fact]
    public async Task PreservesCommentsOnRemovedTokensAndDanglingElse()
    {
        var first = TestSpan.Create("current /*target*/ = /*condition*/ flag /*question*/ ? /*unchanged*/ current /*colon*/ : /*update*/ next");
        var second = TestSpan.Create("field = true ? /*branch*/ field : 7");
        var test = UnchangedAssignments()
            .WithSource($$"""
                class C
                {
                    int M(int current, int next, bool flag, bool outer)
                    {
                        // exterior
                        if (outer)
                            {{first}}; // tail
                        else
                            current = next;
                        return current;
                    }
                    int field;
                    int Property /*declaration*/ => /*arrow*/ {{second}}; // property tail
                }
                """)
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, first)
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, second);

        var original = await test.RunAsync();
        var fixedOutcome = await test
            .Fix(UnchangedAssignmentAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.Equal(
            (await Comments(original.Document)).OrderBy(value => value),
            (await Comments(fixedOutcome.Document)).OrderBy(value => value));
    }

    [Theory]
    [InlineData(ReportDiagnostic.Suppress, false, 0)]
    [InlineData(ReportDiagnostic.Error, false, 1)]
    [InlineData(ReportDiagnostic.Warn, true, 0)]
    public async Task HonorsConfigurationAndGeneratedCode(ReportDiagnostic severity, bool generated, int count)
    {
        var span = TestSpan.Create("current = flag ? current : 1");
        var source = (generated ? "// <auto-generated/>\n" : "")
            + $"class C {{ void M(int current, bool flag) {{ {span}; }} }}";
        var test = UnchangedAssignments()
            .WithSource(source)
            .WithSeverity(severity);

        test = count == 0
            ? test.ExpectNoDiagnostics()
            : test.ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span, DiagnosticSeverity.Error);

        await test.RunAsync();
    }

    [Fact]
    public async Task HonorsPragmaAndSuppressionAttribute()
    {
        var span = TestSpan.Create("current = flag ? current : 1");
        await UnchangedAssignments()
            .WithSource($$"""
                using System.Diagnostics.CodeAnalysis;
                class C
                {
                #pragma warning disable CR1200
                    void A(int current, bool flag) { current = flag ? current : 1; }
                #pragma warning restore CR1200
                    [SuppressMessage("Readability", "CR1200", Justification = "Accepted here")]
                    void B(int current, bool flag) { current = flag ? current : 1; }
                    void D(int current, bool flag) { {{span}}; }
                }
                """)
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span)
            .RunAsync();
    }

    [Fact]
    public async Task LeavesExpressionTreesAndConsumedAssignments()
    {
        await UnchangedAssignments()
            .WithSource("""
                using System;
                using System.Linq.Expressions;
                class C
                {
                    void M(int current, int next, bool flag)
                    {
                        Expression<Func<int, int>> tree = value => flag ? value : next;
                        Use(current = flag ? current : next);
                        var result = current = flag ? current : next;
                        Func<int> lambda = () => current = flag ? current : next;
                    }
                    void Use(int value) { }
                }
                """)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("current = flag ? current : ;")]
    [InlineData("missing = flag ? missing : 1;")]
    public async Task LeavesInvalidCode(string statement)
    {
        await UnchangedAssignments()
            .WithSource("class C { void M(int current, bool flag) { " + statement + " } }")
            .AllowCompilerErrors()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("Missing Broken() => null;", "CS0246")]
    [InlineData("string Broken() => null;", "CS8603")]
    public async Task FixRemainsAvailableWithUnrelatedExistingDiagnostics(string member, string diagnosticId)
    {
        var span = TestSpan.Create("current = flag ? current : 1");
        var test = UnchangedAssignments()
            .WithSource($$"""
                class C
                {
                    int M(int current, bool flag) => {{span}};
                    {{member}}
                }
                """)
            .AllowCompilerErrors()
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span);

        var original = await test.RunAsync();
        var before = (await original.Document.GetSemanticModelAsync())!.GetDiagnostics();
        Assert.Contains(before, diagnostic => diagnostic.Id == diagnosticId);

        var fixedOutcome = await test
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectNoDiagnostics()
            .RunAsync();

        var after = (await fixedOutcome.Document.GetSemanticModelAsync())!.GetDiagnostics();
        Assert.Equal(
            before.Select(item => item.Id + ":" + item.GetMessage()).OrderBy(value => value),
            after.Select(item => item.Id + ":" + item.GetMessage()).OrderBy(value => value));
        Assert.Contains("if (!(flag))", fixedOutcome.Text);
    }

    [Fact]
    public async Task PreservesConditionMutationAndThrowingUpdateAtTheirOriginalSites()
    {
        var span = TestSpan.Create("current = Decide() ? current : Next()");
        await UnchangedAssignments()
            .WithSource($$"""
                using System;
                public class C
                {
                    int current;
                    bool keep;
                    bool fail;
                    string trace = "";
                    bool Decide() { trace += "condition,"; current = 42; return keep; }
                    int Next() { trace += "next,"; current = 20; if (fail) throw new Exception(); return 7; }
                    int Update() => {{span}};
                    public static string Run()
                    {
                        var c = new C { keep = true };
                        var a = c.Update();
                        c.keep = false;
                        var b = c.Update();
                        c.fail = true;
                        try { c.Update(); } catch (Exception) { c.trace += "caught,"; }
                        return $"{a}|{b}|{c.current}|{c.trace}";
                    }
                }
                """)
            .ExpectOutput("42|7|20|condition,condition,next,condition,next,caught,")
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span)
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task DoesNotOmitWholeConditionalUserConversionsOrChangeReturnConversions()
    {
        var span = TestSpan.Create("current = current is null ? null : new C()");
        await UnchangedAssignments()
            .WithSource($$"""
                public class A { public static implicit operator A?(B? value) => new A(); }
                public class B { }
                public class Result
                {
                    public string Text = "";
                    public static implicit operator Result(C? value) => new Result { Text = value is null ? "converted-null" : "converted-value" };
                }
                public class C
                {
                    C? current;
                    A? Unsafe(A? current, B? next) { current = current is null ? null : next; return current; }
                    Result Property => {{span}};
                    public static string Run() => new C().Property.Text;
                }
                """)
            .ExpectOutput("converted-null")
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span)
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Fact]
    public async Task LeavesCallerInformationAndImplicitCollectionObservers()
    {
        await UnchangedAssignments()
            .WithSource("""
                using System;
                using System.Collections;
                using System.Runtime.CompilerServices;
                class Values : IEnumerable
                {
                    public void Add(int value, [CallerLineNumber] int line = 0) { }
                    public IEnumerator GetEnumerator() => Array.Empty<int>().GetEnumerator();
                }
                class C
                {
                    void M(int current, bool flag)
                    {
                        current = flag ? current : Observe();
                        var values = new Values { 1 };
                    }
                    static int Observe([CallerMemberName] string member = "") => 1;
                }
                """)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }

    [Theory]
    [InlineData("class Derived : Base { public Derived() : base() { } }", "new Derived().Line", true)]
    [InlineData("class Derived : Base { public Derived() : this(0) { } public Derived(int value, [CallerLineNumber] int line = 0) : base(line) { } }", "new Derived().Line", true)]
    [InlineData("class Derived() : Base();", "new Derived().Line", true)]
    [InlineData("[Observer] class Derived { }", "((ObserverAttribute)Attribute.GetCustomAttribute(typeof(Derived), typeof(ObserverAttribute))!).Line", true)]
    [InlineData("class Derived : Base { public Derived() : base(123) { } }", "new Derived().Line", false)]
    [InlineData("class Derived : Base { public Derived() : this(0, 123) { } public Derived(int value, [CallerLineNumber] int line = 0) : base(line) { } }", "new Derived().Line", false)]
    [InlineData("class Derived() : Base(123);", "new Derived().Line", false)]
    [InlineData("[Observer(123)] class Derived { }", "((ObserverAttribute)Attribute.GetCustomAttribute(typeof(Derived), typeof(ObserverAttribute))!).Line", false)]
    public async Task ProtectsCallerLinesInConstructorInitializersPrimaryBasesAndAttributes(string declaration, string observe, bool implicitLine)
    {
        var span = TestSpan.Create("current = flag ? current : 1");
        var source = $$"""
            using System;
            using System.Runtime.CompilerServices;
            public class C
            {
                int M(int current, bool flag) => current = flag ? current : 1;
                public static string Run() => ({{observe}}).ToString();
            }
            class Base
            {
                public int Line { get; }
                public Base([CallerLineNumber] int line = 0) { Line = line; }
            }
            class ObserverAttribute : Attribute
            {
                public int Line { get; }
                public ObserverAttribute([CallerLineNumber] int line = 0) { Line = line; }
            }
            {{declaration}}
            """.Mark(span);

        var test = UnchangedAssignments().WithSource(source);
        if (implicitLine)
        {
            var outcome = await test
                .ExpectOutput("18")
                .ExpectNoDiagnostics()
                .RunAsync();
            var argument = Assert.Single(CallerLineArguments(await outcome.Document.GetSyntaxRootAsync(), await outcome.Document.GetSemanticModelAsync()));
            Assert.Equal(18, argument.Value.ConstantValue.Value);
            return;
        }

        test = test
            .ExpectOutput("123")
            .ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span);

        var original = await test.RunAsync();
        Assert.Empty(CallerLineArguments(await original.Document.GetSyntaxRootAsync(), await original.Document.GetSemanticModelAsync()));

        await test
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData("[CallerLineNumber]", "observer?[0]", true)]
    [InlineData("[CallerLineNumber]", "observer?[0, 123]", false)]
    [InlineData("[CallerLineNumber]", "observer?[0, line: 123]", false)]
    [InlineData("", "observer?[0]", false)]
    public async Task ProtectsCallerLinesInConditionalIndexers(string attribute, string access, bool implicitLine)
    {
        var span = TestSpan.Create("current = flag ? current : 1");
        var source = $$"""
            using System.Runtime.CompilerServices;
            public class C
            {
                int M(int current, bool flag) => current = flag ? current : 1;
                static int? Read(Observer? observer) => {{access}};
                public static string Run() => Read(new Observer()) + "|" + (Read(null)?.ToString() ?? "null");
            }
            class Observer
            {
                public int this[int index, {{attribute}} int line = 0] => line;
            }
            """.Mark(span);

        var expected = implicitLine ? "5|null" : attribute.Length == 0 ? "0|null" : "123|null";
        var test = UnchangedAssignments()
            .WithSource(source)
            .ExpectOutput(expected);

        test = implicitLine
            ? test.ExpectNoDiagnostics()
            : test.ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span);

        var original = await test.RunAsync();

        var root = (await original.Document.GetSyntaxRootAsync())!;
        var model = (await original.Document.GetSemanticModelAsync())!;
        var binding = Assert.Single(root.DescendantNodes().OfType<ElementBindingExpressionSyntax>());
        var operation = Assert.IsAssignableFrom<IPropertyReferenceOperation>(model.GetOperation(binding));
        var line = Assert.Single(operation.Arguments, argument => argument.Parameter?.Name == "line");
        Assert.Equal(implicitLine || attribute.Length == 0, line.IsImplicit);
        Assert.Equal(line.Value.ConstantValue.Value + "|null", expected);

        if (implicitLine)
        {
            var assignment = Assert.Single(root.DescendantNodes().OfType<AssignmentExpressionSyntax>());
            var diagnostic = Diagnostic.Create(UnchangedAssignmentAnalyzer.Rule, assignment.GetLocation());
            var actions = new List<CodeAction>();
            await new UnchangedAssignmentCodeFixProvider().RegisterCodeFixesAsync(new CodeFixContext(
                original.Document,
                diagnostic,
                (action, _) => actions.Add(action),
                CancellationToken.None));
            Assert.Empty(actions);
            return;
        }

        await test
            .Fix(UnchangedAssignmentAnalyzer.Rule).On(span)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task FixAllReplansMultipleSitesAndDocuments(FixAllScope scope)
    {
        var mainFirst = TestSpan.Create("current = flag ? current : 1");
        var mainSecond = TestSpan.Create("current = flag ? 2 : current");
        var sameFirst = TestSpan.Create("current = flag ? current : 1");
        var sameSecond = TestSpan.Create("current = flag ? 2 : current");
        var otherFirst = TestSpan.Create("current = flag ? current : 1");
        var otherSecond = TestSpan.Create("current = flag ? 2 : current");

        TestSpan[] remaining = scope switch
        {
            FixAllScope.Document => [sameFirst, sameSecond, otherFirst, otherSecond],
            FixAllScope.Project => [otherFirst, otherSecond],
            _ => [],
        };

        var fixedAll = UnchangedAssignments()
            .WithSource($$"""partial class C { int M(int current, bool flag) { {{mainFirst}}; return {{mainSecond}}; } }""")
            .WithAdditionalSource("Other.cs", $$"""partial class C { int N(int current, bool flag) { {{sameFirst}}; return {{sameSecond}}; } }""")
            .WithAdditionalProject("Third.cs", $$"""partial class C { int M(int current, bool flag) { {{otherFirst}}; return {{otherSecond}}; } }""")
            .Fix(UnchangedAssignmentAnalyzer.Rule).OnAll(scope)
            .ExpectCompiles();

        fixedAll = remaining.Length == 0
            ? fixedAll.ExpectNoDiagnostics()
            : remaining.Aggregate(
                fixedAll,
                (chain, span) => chain.ExpectDiagnostic(UnchangedAssignmentAnalyzer.Rule, span));

        await fixedAll.RunAsync();
    }

    [Theory]
    [InlineData("void M(int next, bool flag) { current = flag ? current : next; }", "\n")]
    [InlineData("void M(int next, bool flag) { current = flag ? current : next; }", "\r\n")]
    [InlineData("void M(int next, bool flag) { current = flag /* keep */ ? current : next; }", "\n")]
    [InlineData("void M(int next, bool flag) { current = flag /* keep */ ? current : next; }", "\r\n")]
    [InlineData("int M(int next, bool flag) => current = flag ? current : next;", "\n")]
    [InlineData("int M(int next, bool flag) => current = flag ? current : next;", "\r\n")]
    [InlineData("int M(int next, bool flag) => current = flag // keep\n        ? current\n        : Math.Abs(\n            next);", "\n")]
    [InlineData("int M(int next, bool flag) => current = flag // keep\n        ? current\n        : Math.Abs(\n            next);", "\r\n")]
    public async Task KeepsTheLineEndingOfTheFile(string member, string lineBreak)
    {
        var source = $$"""
            using System;
            class C
            {
                int current;
                {{member}}
            }
            """.ReplaceLineEndings(lineBreak);

        var outcome = await UnchangedAssignments()
            .WithSource(source)
            .Fix(UnchangedAssignmentAnalyzer.Rule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();

        Assert.NotEqual(source, outcome.Text);
        Assert.Equal(outcome.Text.ReplaceLineEndings(lineBreak), outcome.Text);
    }

    private static CodeFixTestBuilder<UnchangedAssignmentAnalyzer, UnchangedAssignmentCodeFixProvider, DefaultVerifier> UnchangedAssignments()
    {
        return Fixes.For<UnchangedAssignmentAnalyzer, UnchangedAssignmentCodeFixProvider>(Projects.Preview);
    }

    private static IArgumentOperation[] CallerLineArguments(SyntaxNode? root, SemanticModel? model)
    {
        return root!.DescendantNodes()
            .Where(node => node is ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax or AttributeSyntax)
            .Select(modelNode => model!.GetOperation(modelNode))
            .Where(operation => operation is not null)
            .SelectMany(operation => operation!.DescendantsAndSelf().OfType<IArgumentOperation>())
            .Where(argument => argument.IsImplicit && argument.Parameter?.Name == "line")
            .ToArray();
    }

    private static async Task<string[]> Comments(Document document)
    {
        return (await document.GetSyntaxRootAsync())!
            .DescendantTrivia()
            .Where(trivia => trivia.ToString().StartsWith("//", StringComparison.Ordinal) || trivia.ToString().StartsWith("/*", StringComparison.Ordinal))
            .Select(trivia => trivia.ToString())
            .ToArray();
    }
}
