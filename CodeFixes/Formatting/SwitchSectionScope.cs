using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodingRules;

/// <summary>
/// All sections of a switch share one scope. Braces give a section its own, which is only
/// safe when nothing depends on the shared one.
/// </summary>
internal static class SwitchSectionScope
{
    public static bool CanBecomeBlock(SwitchSectionSyntax section, SemanticModel model, CancellationToken token)
    {
        // A directive can put the end of the section into code that isn't compiled now.
        if (section.Statements.Any(statement => statement.ContainsDirectives))
        {
            return false;
        }

        if (CallerInformation.AffectedDefaults(section, section, model))
        {
            return false;
        }

        if (DeclaresNamesForOtherSections(section, model, token))
        {
            return false;
        }

        return !MayReuseCapturedVariables(section, model);
    }

    private static bool DeclaresNamesForOtherSections(SwitchSectionSyntax section, SemanticModel model, CancellationToken token)
    {
        var declared = section.Statements
            .SelectMany(statement => statement.DescendantNodesAndSelf())
            .Select(node => model.GetDeclaredSymbol(node, token))
            .OfType<ISymbol>()
            .ToImmutableHashSet(SymbolEqualityComparer.Default);
        if (declared.IsEmpty)
        {
            return false;
        }

        var names = declared.Select(symbol => symbol.Name).ToImmutableHashSet();
        return section.Parent!
            .DescendantNodes(node => node != section)
            .OfType<SimpleNameSyntax>()
            .Where(name => names.Contains(name.Identifier.ValueText))
            .Select(name => model.GetSymbolInfo(name, token).Symbol?.OriginalDefinition)
            .OfType<ISymbol>()
            .Any(declared.Contains);
    }

    /// <summary>
    /// A <c>goto case</c> can run a section again. A lambda then sees the same variable as
    /// before when the switch owns it, but a new one when the section does.
    /// </summary>
    private static bool MayReuseCapturedVariables(SwitchSectionSyntax section, SemanticModel model)
    {
        var jumpsToSections = section.Parent!
            .DescendantNodes()
            .Any(node => node.IsKind(SyntaxKind.GotoCaseStatement) || node.IsKind(SyntaxKind.GotoDefaultStatement));
        if (!jumpsToSections)
        {
            return false;
        }

        var flow = model.AnalyzeDataFlow(section.Statements.First(), section.Statements.Last());
        if (flow is not { Succeeded: true })
        {
            return true;
        }

        return flow.VariablesDeclared.Any(variable => flow.Captured.Contains(variable));
    }
}
