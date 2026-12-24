using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodingRules;

/// <summary>
/// CR0807 reports a <c>switch</c> section whose statements aren't in one pair of braces. A
/// section that only holds labels has no statements, so it isn't reported.
/// </summary>
/// <remarks>
/// The code fix adds the braces, except where they would break or change the code. Such a
/// section is only reported:
/// <list type="bullet">
/// <item>its variables, local functions or labels are used in another section, in its own
/// label or in code that this build leaves out, because braces would hide them;</item>
/// <item>a <c>goto case</c> or <c>goto default</c> can run it again while a lambda still holds
/// one of its variables, because each run would then get a new variable;</item>
/// <item>the added lines would change a value such as <c>[CallerLineNumber]</c>;</item>
/// <item>its statements contain a preprocessor directive.</item>
/// </list>
/// </remarks>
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
