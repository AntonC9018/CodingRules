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

        if (NamedArgumentObservers.Affected(section, model, token))
        {
            return false;
        }

        var declared = DeclaredInSharedScope(section, model);
        if (declared.IsEmpty)
        {
            return true;
        }

        var hiddenTokens = NotCompiledTokens(section.Parent!).ToArray();
        return !AreUsedOutside(section, declared, hiddenTokens, model, token)
            && !MayReuseCapturedVariables(section, declared, hiddenTokens, model);
    }

    /// <summary>
    /// The variables, local functions and labels that braces would take away from the other
    /// sections. The label sees them too, but no name from a nested block.
    /// </summary>
    private static ImmutableHashSet<ISymbol> DeclaredInSharedScope(SwitchSectionSyntax section, SemanticModel model)
    {
        var position = section.SpanStart;
        return model.LookupSymbols(position)
            .Concat(model.LookupLabels(position))
            .Where(symbol => symbol.DeclaringSyntaxReferences.Any(IsInStatements))
            .ToImmutableHashSet(SymbolEqualityComparer.Default);

        bool IsInStatements(SyntaxReference reference) =>
            reference.SyntaxTree == section.SyntaxTree
            && reference.Span.Start >= section.Statements.First().SpanStart
            && reference.Span.End <= section.Statements.Last().Span.End;
    }

    /// <summary>The code of the switch that a conditional directive leaves out of this build.</summary>
    private static IEnumerable<SyntaxToken> NotCompiledTokens(SyntaxNode switchStatement) =>
        switchStatement.DescendantTrivia()
            .Where(trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia))
            .SelectMany(trivia => SyntaxFactory.ParseTokens(trivia.ToString()));

    private static bool AreUsedOutside(
        SwitchSectionSyntax section,
        ImmutableHashSet<ISymbol> declared,
        IReadOnlyCollection<SyntaxToken> hiddenTokens,
        SemanticModel model,
        CancellationToken token)
    {
        var names = declared.Select(symbol => symbol.Name).ToImmutableHashSet();
        if (hiddenTokens.Any(hidden => names.Contains(hidden.ValueText)))
        {
            return true;
        }

        // The labels of the section itself stay outside its braces.
        return section.Parent!
            .DescendantNodes(node => node.Parent != section || node is not StatementSyntax)
            .OfType<SimpleNameSyntax>()
            .Where(name => names.Contains(name.Identifier.ValueText))
            .Select(name => model.GetSymbolInfo(name, token))
            .SelectMany(info => info.CandidateSymbols.Add(info.Symbol!))
            .Any(symbol => symbol is not null && declared.Contains(symbol.OriginalDefinition));
    }

    /// <summary>
    /// A <c>goto case</c> can run a section again. A lambda then sees the same variable as
    /// before when the switch owns it, but a new one when the section does.
    /// </summary>
    private static bool MayReuseCapturedVariables(
        SwitchSectionSyntax section,
        ImmutableHashSet<ISymbol> declared,
        IReadOnlyCollection<SyntaxToken> hiddenTokens,
        SemanticModel model)
    {
        var jumpsToSections = section.Parent!
            .DescendantNodes()
            .Any(node => node.IsKind(SyntaxKind.GotoCaseStatement) || node.IsKind(SyntaxKind.GotoDefaultStatement));
        if (!jumpsToSections && !hiddenTokens.Any(hidden => hidden.IsKind(SyntaxKind.GotoKeyword)))
        {
            return false;
        }

        var flow = model.AnalyzeDataFlow(section.Statements.First(), section.Statements.Last());
        if (flow is not { Succeeded: true })
        {
            return true;
        }

        return flow.Captured.Any(declared.Contains);
    }
}
