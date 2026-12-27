using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Roslynator.CSharp.Analysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed partial class FormattingReuseTests
{
    [Theory]
    [InlineData("&&")]
    [InlineData("||")]
    public async Task BooleanFixIsWithheldWhenCallerArgumentExpressionCapturesWrappedOperator(string op)
    {
        var operatorSpan = TestSpan.Create(op);
        var source = $$"""
            using System.Runtime.CompilerServices;
            class C
            {
                static string Capture(bool value, [CallerArgumentExpression("value")] string text = "") => text;
                static string M(bool a, bool b)
                {
                    return Capture(a {{operatorSpan}}
                        b);
                }
            }
            """;

        await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule, operatorSpan)
            .ExpectNoFix(LeadingBooleanOperatorAnalyzer.Rule, operatorSpan)
            .RunAsync();
    }

    [Theory]
    [InlineData("Capture(!(a &&\n            b))")]
    [InlineData("new Box(a &&\n            b)")]
    [InlineData("new C()[a &&\n            b]")]
    [InlineData("new Bag { a &&\n            b }")]
    [InlineData("(a &&\n            b).ExtensionCapture()")]
    public async Task BooleanFixIsWithheldAcrossCallerArgumentExpressionSites(string expression)
    {
        var operatorSpan = TestSpan.Create("&&");
        var markedExpression = expression.Mark(operatorSpan);
        var source = $$"""
            using System.Collections;
            using System.Runtime.CompilerServices;
            static class Extensions
            {
                public static string ExtensionCapture(
                    this bool value,
                    [CallerArgumentExpression("value")] string text = "") => text;
            }
            class Box
            {
                public Box(bool value, [CallerArgumentExpression("value")] string text = "") { }
            }
            class Bag : IEnumerable
            {
                public void Add(bool value, [CallerArgumentExpression("value")] string text = "") { }
                public IEnumerator GetEnumerator() => throw new System.NotImplementedException();
            }
            class C
            {
                public string this[bool value, [CallerArgumentExpression("value")] string text = ""] => text;
                static string Capture(bool value, [CallerArgumentExpression("value")] string text = "") => text;
                static object M(bool a, bool b)
                {
                    return {{markedExpression}};
                }
            }
            """;

        await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule, operatorSpan)
            .ExpectNoFix(LeadingBooleanOperatorAnalyzer.Rule, operatorSpan)
            .RunAsync();
    }

    [Fact]
    public async Task BooleanFixIsWithheldForAttributeCallerArgumentExpression()
    {
        var operatorSpan = TestSpan.Create("&&");
        var source = $$"""
            using System;
            using System.Runtime.CompilerServices;
            sealed class ObserveAttribute : Attribute
            {
                public ObserveAttribute(bool value, [CallerArgumentExpression("value")] string text = "") { }
            }
            [Observe(true {{operatorSpan}}
                false)]
            class C { }
            """;

        await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule, operatorSpan)
            .ExpectNoFix(LeadingBooleanOperatorAnalyzer.Rule, operatorSpan)
            .RunAsync();
    }

    [Fact]
    public async Task BooleanFixStillAppliesWhenCallerArgumentExpressionIsExplicitOrUnrelated()
    {
        var explicitSpan = TestSpan.Create("&&");
        var unrelatedSpan = TestSpan.Create("||");
        var beforeLineSpan = TestSpan.Create("&&");
        var source = $$"""
            using System.Runtime.CompilerServices;
            public class C
            {
                static string Capture(bool value, [CallerArgumentExpression("value")] string text = "") => text;
                static string CaptureFirst(bool first, bool second, [CallerArgumentExpression("first")] string text = "") => text;
                static int Line([CallerLineNumber] int line = 0) => line;

                public static string Run()
                {
                    bool a = true;
                    bool b = false;
                    var first = Capture(a {{explicitSpan}}
                        b, "explicit");
                    var second = CaptureFirst(a, a {{unrelatedSpan}}
                        b);
                    bool third = a {{beforeLineSpan}}
                        b;
                    return first + "|" + second + "|" + third + "|" + Line();
                }
            }
            """;

        var outcome = await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule, explicitSpan)
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule, unrelatedSpan)
            .ExpectDiagnostic(LeadingBooleanOperatorAnalyzer.Rule, beforeLineSpan)
            .Fix(LeadingBooleanOperatorAnalyzer.Rule).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.Contains("Capture(a\n            && b, \"explicit\")", outcome.Text);
        Assert.Contains("CaptureFirst(a, a\n            || b)", outcome.Text);
        Assert.Contains("bool third = a\n            && b;", outcome.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(DiagnosticIds.LeadingBooleanOperator)]
    public async Task BooleanFixAllSkipsCapturedExpressionAndFixesSafeOperators(string? equivalenceKey)
    {
        var source = """
            using System.Runtime.CompilerServices;
            public class C
            {
                static string Capture(bool value, [CallerArgumentExpression("value")] string text = "") => text;
                static string First(bool a, bool b)
                {
                    return Capture(a &&
                        b);
                }
                static bool Chained(bool a, bool b, bool c)
                {
                    return a &&
                        b &&
                        c;
                }
                static string Last(bool a, bool b)
                {
                    return Capture(a ||
                        b);
                }
                public static string Run() => First(true, false) + "|" + Chained(true, true, false) + "|" + Last(false, true);
            }
            """;
        var analyzed = await Analyzers.For<LeadingBooleanOperatorAnalyzer>(Projects.Preview)
            .WithEditorConfig(GlobalConfigAsEditorConfig)
            .WithSource(source)
            .ExpectDiagnosticCount(LeadingBooleanOperatorAnalyzer.Rule, 4)
            .RunAsync();

        var provider = new LeadingBooleanOperatorCodeFixProvider();
        var context = new FixAllContext(
            analyzed.Document,
            provider,
            FixAllScope.Document,
            equivalenceKey,
            provider.FixableDiagnosticIds,
            new KnownDiagnostics(analyzed.Diagnostics),
            CancellationToken.None);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        Assert.NotNull(action);
        var operations = await action.GetOperationsAsync(CancellationToken.None);
        var operation = Assert.Single(operations.OfType<ApplyChangesOperation>());
        var changed = operation.ChangedSolution.GetDocument(analyzed.Document.Id)!;
        var text = (await changed.GetTextAsync()).ToString();

        Assert.Contains("Capture(a &&\n            b)", text);
        Assert.Contains("Capture(a ||\n            b)", text);
        Assert.Contains("return a\n            && b\n            && c;", text);

        var remaining = await FormattingAnalyzers()
            .WithSource(text)
            .ExpectCompiles()
            .ExpectDiagnosticCount(LeadingBooleanOperatorAnalyzer.Rule, 2)
            .RunAsync();

        Assert.Equal(2, remaining.Diagnostics.Length);
    }

    [Theory]
    [InlineData("static int Next() => Line(); static int Line([CallerLineNumber] int line = 0) => line;")]
    [InlineData("static object Next() => new Payload(); class Payload { public Payload([CallerLineNumber] int line = 0) { } }")]
    [InlineData("public int this[int index, [CallerLineNumber] int line = 0] => line; int Next() => this[0];")]
    [InlineData("[Observe] class Next { } class ObserveAttribute : System.Attribute { public ObserveAttribute([CallerLineNumber] int line = 0) { } }")]
    [InlineData("class Base { public Base([CallerLineNumber] int line = 0) { } } class Next : Base { public Next() : base() { } }")]
    [InlineData("class Base { public Base([CallerLineNumber] int line = 0) { } } class Next() : Base() { }")]
    [InlineData("static int? Next() => NullableLine(); static int? NullableLine([CallerLineNumber] int? line = null) => line;")]
    public async Task ExpressionBodyFixIsWithheldWhenLaterCallerLineNumberWouldChange(string trailingMembers)
    {
        var arrow = TestSpan.Create("=> System.Math.Abs(\n        -1)");
        var source = $$"""
            using System.Runtime.CompilerServices;
            class C
            {
                int M() {{arrow}};
                {{trailingMembers}}
            }
            """;

        await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(Rcs1016, arrow)
            .ExpectNoFix(Rcs1016, arrow)
            .RunAsync();
    }

    [Fact]
    public async Task ExpressionBodyFixIsWithheldWhenBodyContainsCallerLineNumberOrMultilineCapturedArgument()
    {
        var lineArrow = TestSpan.Create("=> Use(\n        Line())");
        var captureArrow = TestSpan.Create("=> Capture(\n        1 +\n        2)");
        var source = $$"""
            using System.Runtime.CompilerServices;
            class C
            {
                static int Use(int value) => value;
                static int Line([CallerLineNumber] int line = 0) => line;
                static string Capture(int value, [CallerArgumentExpression("value")] string text = "") => text;

                int WithLine() {{lineArrow}};
                string WithCapture() {{captureArrow}};
            }
            """;

        await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(Rcs1016, lineArrow)
            .ExpectDiagnostic(Rcs1016, captureArrow)
            .ExpectNoFix(Rcs1016, lineArrow)
            .ExpectNoFix(Rcs1016, captureArrow)
            .RunAsync();
    }

    [Fact]
    public async Task ExpressionBodyFixStillAppliesWhenCallerObserversAreUnaffected()
    {
        var afterObserver = TestSpan.Create("=> System.Math.Abs(\n        -1)");
        var singleLineCapture = TestSpan.Create("=> Capture(\n        1 + 2)");
        var source = $$"""
            using System.Runtime.CompilerServices;
            public class C
            {
                static int Line([CallerLineNumber] int line = 0) => line;
                static string Capture(int value, [CallerArgumentExpression("value")] string text = "") => text;

                static int Earlier() => Line();
                static int After() {{afterObserver}};
                static string Captured() {{singleLineCapture}};
                static int ExplicitLater() => Line(line: 42);

                public static string Run() => Earlier() + "|" + After() + "|" + Captured() + "|" + ExplicitLater();
            }
            """;

        var outcome = await FormattingFixes()
            .WithSource(source)
            .ExpectCompiles()
            .ExpectDiagnostic(Rcs1016, afterObserver)
            .ExpectDiagnostic(Rcs1016, singleLineCapture)
            .Fix(RoslynatorIds.BlockOrExpressionBody).OnAll(FixAllScope.Document)
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .ExpectSameOutput()
            .RunAsync();

        Assert.DoesNotContain("After() =>", outcome.Text);
        Assert.DoesNotContain("Captured() =>", outcome.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(RoslynatorIds.BlockOrExpressionBody + ".UseBlockBody")]
    public async Task ExpressionBodyFixAllSkipsBodyBeforeCallerLineNumberAndFixesBodyAfterIt(string? equivalenceKey)
    {
        var source = """
            using System.Runtime.CompilerServices;
            public class C
            {
                static int Before() => System.Math.Abs(
                    -1);
                static int Observe() => Line();
                static int Line([CallerLineNumber] int line = 0) => line;
                static int After() => System.Math.Abs(
                    -2);
                public static string Run() => Before() + "|" + Observe() + "|" + After();
            }
            """;
        var analyzed = await Analyzers.For<UseBlockBodyOrExpressionBodyAnalyzer>(Projects.Preview)
            .WithEditorConfig(GlobalConfigAsEditorConfig)
            .WithSource(source)
            .ExpectDiagnosticCount(Rcs1016, 2)
            .RunAsync();

        var provider = new ExpressionBodyCodeFixProvider();
        var context = new FixAllContext(
            analyzed.Document,
            provider,
            FixAllScope.Document,
            equivalenceKey,
            provider.FixableDiagnosticIds,
            new KnownDiagnostics(analyzed.Diagnostics),
            CancellationToken.None);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        Assert.NotNull(action);
        var operations = await action.GetOperationsAsync(CancellationToken.None);
        var operation = Assert.Single(operations.OfType<ApplyChangesOperation>());
        var changed = operation.ChangedSolution.GetDocument(analyzed.Document.Id)!;
        var text = (await changed.GetTextAsync()).ToString();

        Assert.Contains("static int Before() => System.Math.Abs(\n        -1);", text);
        Assert.DoesNotContain("static int After() =>", text);

        await FormattingAnalyzers()
            .WithSource(text)
            .ExpectCompiles()
            .ExpectDiagnosticCount(Rcs1016, 1)
            .RunAsync();
    }
}
