using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodingRules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SwitchSectionBracesAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Rule = new(
        DiagnosticIds.SwitchSectionBraces,
        "Use braces for switch sections",
        "Put all statements of this switch section in one pair of braces",
        "Readability",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SwitchSection);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var section = (SwitchSectionSyntax) context.Node;
        // The parser accepts labels without statements at the end of an unfinished switch.
        if (section.Statements.Count == 0)
        {
            return;
        }

        if (section.Statements is [BlockSyntax])
        {
            return;
        }

        var label = section.Labels.Last();
        context.ReportDiagnostic(Diagnostic.Create(Rule, label.GetLocation()));
    }
}
