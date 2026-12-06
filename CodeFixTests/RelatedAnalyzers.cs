using Microsoft.CodeAnalysis.Diagnostics;

namespace CodingRules;

/// <summary>
/// The rules which must also accept the result of a fix. Add them with
/// <c>WithAdditionalAnalyzers</c>.
/// </summary>
internal static class RelatedAnalyzers
{
    /// <summary>For statement operations and inline conditions.</summary>
    public static DiagnosticAnalyzer[] OfConditions()
    {
        return [new ExplicitReturnDecisionAnalyzer(), new NestedReturnDecisionAnalyzer()];
    }

    public static DiagnosticAnalyzer[] OfPipelines()
    {
        return [new StatementOperationAnalyzer(), new InlineConditionAnalyzer(), .. OfConditions()];
    }

    public static DiagnosticAnalyzer[] OfCompoundPredicates()
    {
        return [new PipelineAnalyzer(), .. OfPipelines()];
    }

    public static DiagnosticAnalyzer[] OfSpans()
    {
        return [new NamedArgumentAnalyzer(), new PrimitiveSentinelAnalyzer(), .. OfCompoundPredicates()];
    }
}
