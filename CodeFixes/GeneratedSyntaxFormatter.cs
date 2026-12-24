using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Options;
using Microsoft.CodeAnalysis.Text;

#pragma warning disable RS0030 // This is the one place that may use the banned formatting APIs.

namespace CodingRules;

/// <summary>
/// The only place that formats fixed code and chooses its line endings, so that every
/// fix writes the line endings of the edited file. Other code can't call the Roslyn
/// formatter: build/BannedSymbols.txt forbids it.
/// </summary>
internal static class GeneratedSyntaxFormatter
{
    /// <summary>
    /// Formats the nodes that carry <see cref="Formatter.Annotation"/>. Generated code stays
    /// compact: no blank line separates it from its neighbours, and a declared type stays
    /// on the line of its name.
    /// </summary>
    public static async Task<Document> FormatAsync(Document changed, Document original, CancellationToken token)
    {
        var newline = await NewLineAsync(original, token).ConfigureAwait(false);
        var root = await changed.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (root is not null)
        {
            changed = changed.WithSyntaxRoot(Compact(UseNewLine(root, newline), newline));
        }

        return await FormatAnnotatedAsync(changed, newline, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Formats the nodes that carry <see cref="Formatter.Annotation"/> with the formatter's own
    /// blank lines, and gives every line break in and around them the same ending.
    /// </summary>
    public static async Task<Document> FormatWithBlankLinesAsync(Document changed, Document original, CancellationToken token)
    {
        var newline = await NewLineAsync(original, token).ConfigureAwait(false);
        var formatted = await FormatAnnotatedAsync(changed, newline, token).ConfigureAwait(false);
        var root = await formatted.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (root is null) return formatted;
        var lineBreaks = root.GetAnnotatedNodes(Formatter.Annotation)
            .SelectMany(node => node.DescendantTrivia())
            .Where(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            .Distinct();
        return formatted.WithSyntaxRoot(root.ReplaceTrivia(lineBreaks, (_, _) => SyntaxFactory.EndOfLine(newline)));
    }

    /// <summary>Formats a span of a document whose text was edited.</summary>
    public static async Task<Document> FormatSpanAsync(Document changed, TextSpan span, Document original, CancellationToken token)
    {
        var newline = await NewLineAsync(original, token).ConfigureAwait(false);
        var options = await OptionsAsync(changed, newline, token).ConfigureAwait(false);
        return await Formatter.FormatAsync(changed, span, options, token).ConfigureAwait(false);
    }

    /// <summary>
    /// The line ending for generated code. A recognised end_of_line setting wins, then the
    /// file's first line break; a file on one line gets the default of the workspace.
    /// </summary>
    public static async Task<string> NewLineAsync(Document document, CancellationToken token)
    {
        var tree = await document.GetSyntaxTreeAsync(token).ConfigureAwait(false);
        if (tree is not null
            && document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(tree)
                .TryGetValue("end_of_line", out var configured))
        {
            switch (configured.Trim())
            {
                case "lf":
                    return "\n";
                case "crlf":
                    return "\r\n";
                case "cr":
                    return "\r";
            }
        }

        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        var firstLine = text.Lines[0];
        if (firstLine.EndIncludingLineBreak > firstLine.End)
        {
            return text.ToString(TextSpan.FromBounds(firstLine.End, firstLine.EndIncludingLineBreak));
        }

        var options = await document.GetOptionsAsync(token).ConfigureAwait(false);
        return options.GetOption(FormattingOptions.NewLine, document.Project.Language);
    }

    /// <summary>Lets no other code follow <paramref name="node"/> on its last line.</summary>
    public static T WithLineEnd<T>(T node)
        where T : SyntaxNode
    {
        var trailing = node.GetTrailingTrivia();
        if (trailing.Any(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            return node;
        }

        return node.WithTrailingTrivia(trailing.Add(SyntaxFactory.ElasticCarriageReturnLineFeed));
    }

    private static async Task<Document> FormatAnnotatedAsync(Document changed, string newline, CancellationToken token)
    {
        var options = await OptionsAsync(changed, newline, token).ConfigureAwait(false);
        return await Formatter.FormatAsync(changed, Formatter.Annotation, options, token).ConfigureAwait(false);
    }

    private static async Task<OptionSet> OptionsAsync(Document document, string newline, CancellationToken token)
    {
        var options = await document.GetOptionsAsync(token).ConfigureAwait(false);
        return options.WithChangedOption(FormattingOptions.NewLine, document.Project.Language, newline);
    }

    /// <summary>
    /// The formatter keeps a synthesized line break as written when the line after it
    /// is already indented correctly, so the break must have the right ending beforehand.
    /// Only generated syntax has elastic trivia; line breaks from the file stay unchanged.
    /// </summary>
    private static SyntaxNode UseNewLine(SyntaxNode root, string newline)
    {
        var lineBreaks = root.DescendantTrivia().Where(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia) && IsElastic(trivia));
        return root.ReplaceTrivia(lineBreaks, (_, _) => SyntaxFactory.ElasticEndOfLine(newline));
    }

    /// <summary>
    /// The formatter separates a block from the next statement or switch section with a blank line
    /// when the trivia between them is elastic, as it is on synthesized tokens.
    /// A concrete line break after each generated closing brace keeps one line.
    /// Code from the file has no elastic trivia and stays as written, because a call
    /// in it can observe its text through CallerArgumentExpression.
    /// </summary>
    internal static SyntaxNode Compact(SyntaxNode root, string newline)
    {
        var generated = root.GetAnnotatedNodes(Formatter.Annotation).SelectMany(node => node.DescendantTokens()).ToArray();
        var braces = generated.Where(token => token.IsKind(SyntaxKind.CloseBraceToken) && FollowsOnNextLine(token.GetNextToken())
            && token.TrailingTrivia.Concat(token.GetNextToken().LeadingTrivia).Any(IsElastic));
        var followers = braces.Select(token => token.GetNextToken());
        var typeEnds = generated.Where(IsDeclaredTypeEnd);
        var changes = new Dictionary<SyntaxToken, Change>();
        foreach (var brace in braces) changes[brace] = Change.BreakAfter;
        foreach (var follower in followers) changes[follower] = changes.TryGetValue(follower, out var existing) ? existing | Change.Inelastic : Change.Inelastic;
        foreach (var typeEnd in typeEnds) changes[typeEnd] = changes.TryGetValue(typeEnd, out var existing) ? existing | Change.SpaceAfter : Change.SpaceAfter;
        return root.ReplaceTokens(changes.Keys, (original, rewritten) => Apply(rewritten, changes[original], newline));
    }

    [System.Flags]
    private enum Change
    {
        BreakAfter = 1,
        Inelastic = 2,
        SpaceAfter = 4,
    }

    private static SyntaxToken Apply(SyntaxToken token, Change change, string newline)
    {
        if ((change & Change.Inelastic) != 0)
        {
            token = token.WithLeadingTrivia(Concrete(token.LeadingTrivia));
        }

        if ((change & Change.BreakAfter) != 0)
        {
            var trailing = Concrete(token.TrailingTrivia);
            token = token.WithTrailingTrivia(trailing.Any(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia))
                ? trailing : trailing.Add(SyntaxFactory.EndOfLine(newline)));
        }

        if ((change & Change.SpaceAfter) != 0 && token.TrailingTrivia.Any(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia) && IsElastic(trivia))
            && token.TrailingTrivia.All(trivia => trivia.Kind() is SyntaxKind.EndOfLineTrivia or SyntaxKind.WhitespaceTrivia))
        {
            token = token.WithTrailingTrivia(SyntaxFactory.Space);
        }

        return token;
    }

    private static SyntaxTriviaList Concrete(SyntaxTriviaList trivia) =>
        SyntaxFactory.TriviaList(trivia.Where(item => !IsElastic(item)));

    private static bool IsElastic(SyntaxTrivia trivia) => trivia.HasAnnotation(SyntaxAnnotation.ElasticAnnotation);

    private static bool FollowsOnNextLine(SyntaxToken token) => StartsStatement(token) || StartsSwitchSection(token);

    private static bool StartsSwitchSection(SyntaxToken token) =>
        token.Parent?.FirstAncestorOrSelf<SwitchSectionSyntax>() is { } section && section.GetFirstToken() == token;

    // The first token of a statement, other than a continuation such as else or catch.
    private static bool StartsStatement(SyntaxToken token) =>
        token.Parent?.FirstAncestorOrSelf<StatementSyntax>() is { } statement && statement.GetFirstToken() == token
        && statement.Parent is BlockSyntax or SwitchSectionSyntax;

    // The last token of the type in a declaration, which must stay on its name's line.
    private static bool IsDeclaredTypeEnd(SyntaxToken token) => token.Parent?.AncestorsAndSelf().OfType<TypeSyntax>().LastOrDefault() is { } type
        && type.GetLastToken() == token
        && type.Parent is VariableDeclarationSyntax or LocalFunctionStatementSyntax or MethodDeclarationSyntax or ParameterSyntax;
}
