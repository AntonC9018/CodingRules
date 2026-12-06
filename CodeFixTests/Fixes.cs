using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using SourceGeneration.Testing;

namespace CodingRules;

/// <summary>Starts code fix tests.</summary>
internal static class Fixes
{
    public static CodeFixTestBuilder<CompoundPredicateAnalyzer, CompoundPredicateCodeFixProvider, DefaultVerifier> CompoundPredicates()
    {
        return For<CompoundPredicateAnalyzer, CompoundPredicateCodeFixProvider>(Projects.Preview);
    }

    public static CodeFixTestBuilder<InlineConditionAnalyzer, InlineConditionCodeFixProvider, DefaultVerifier> InlineConditions()
    {
        return For<InlineConditionAnalyzer, InlineConditionCodeFixProvider>(Projects.CSharp12);
    }

    public static CodeFixTestBuilder<NamedArgumentAnalyzer, NamedArgumentCodeFixProvider, DefaultVerifier> NamedArguments()
    {
        var project = Projects.Preview.WithReference(typeof(AllowPositionalArgumentsAttribute).Assembly);
        return For<NamedArgumentAnalyzer, NamedArgumentCodeFixProvider>(project);
    }

    public static CodeFixTestBuilder<PipelineAnalyzer, PipelineCodeFixProvider, DefaultVerifier> Pipelines()
    {
        return For<PipelineAnalyzer, PipelineCodeFixProvider>(Projects.Preview);
    }

    public static CodeFixTestBuilder<PrimitiveSentinelAnalyzer, PrimitiveSentinelCodeFixProvider, DefaultVerifier> Sentinels()
    {
        return For<PrimitiveSentinelAnalyzer, PrimitiveSentinelCodeFixProvider>(Projects.Preview);
    }

    public static CodeFixTestBuilder<SpanTextAnalyzer, SpanTextCodeFixProvider, DefaultVerifier> Spans()
    {
        return For<SpanTextAnalyzer, SpanTextCodeFixProvider>(Projects.CSharp12);
    }

    public static CodeFixTestBuilder<StatementOperationAnalyzer, StatementOperationCodeFixProvider, DefaultVerifier> StatementOperations()
    {
        return For<StatementOperationAnalyzer, StatementOperationCodeFixProvider>(Projects.Preview);
    }

    public static CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier> For<TAnalyzer, TCodeFix>(RoslynTestProject project)
        where TAnalyzer : DiagnosticAnalyzer, new()
        where TCodeFix : CodeFixProvider, new()
    {
        return new CodeFixTestBuilder<TAnalyzer, TCodeFix, DefaultVerifier>(project);
    }
}
