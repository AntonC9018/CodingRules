using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace CodingRules;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SwitchSectionBracesCodeFixProvider)), Shared]
public sealed class SwitchSectionBracesCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(DiagnosticIds.SwitchSectionBraces);

    // One pass over the original document also fixes a switch inside a section of another one.
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
    {
        var starts = diagnostics.Select(diagnostic => diagnostic.Location.SourceSpan.Start);
        var sections = await FixableSectionsAsync(document, starts, context.CancellationToken).ConfigureAwait(false);
        return await AddBracesAsync(document, sections, context.CancellationToken).ConfigureAwait(false);
    });

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var sections = await FixableSectionsAsync(context.Document, [context.Span.Start], context.CancellationToken).ConfigureAwait(false);
        if (sections.Count == 0)
        {
            return;
        }

        var action = CodeAction.Create(
            "Add braces",
            cancellation => AddBracesAsync(context.Document, sections, cancellation),
            DiagnosticIds.SwitchSectionBraces);
        context.RegisterCodeFix(action, context.Diagnostics);
    }

    private static async Task<IReadOnlyCollection<SwitchSectionSyntax>> FixableSectionsAsync(
        Document document,
        IEnumerable<int> starts,
        CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return [];
        }

        return starts
            .Select(start => root.FindToken(start).Parent?.FirstAncestorOrSelf<SwitchSectionSyntax>())
            .OfType<SwitchSectionSyntax>()
            .Where(section => SwitchSectionScope.CanBecomeBlock(section, model, token))
            .ToArray();
    }

    private static async Task<Document> AddBracesAsync(
        Document document,
        IReadOnlyCollection<SwitchSectionSyntax> sections,
        CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        var options = await document.GetOptionsAsync(token).ConfigureAwait(false);
        var tabSize = options.GetOption(FormattingOptions.TabSize, document.Project.Language);
        var changedRoot = root!.ReplaceNodes(sections, (original, section) =>
        {
            var lines = original.Statements.Zip(section.Statements, (before, statement) => OnOwnLine(statement, before, text, tabSize));
            var block = ToBlock(section.Statements, lines).WithAdditionalAnnotations(Formatter.Annotation);
            return section.WithStatements(SyntaxFactory.SingletonList<StatementSyntax>(block));
        });
        var changed = document.WithSyntaxRoot(changedRoot);
        return await GeneratedSyntaxFormatter.FormatAsync(changed, document, token).ConfigureAwait(false);
    }

    private static BlockSyntax ToBlock(SyntaxList<StatementSyntax> statements, IEnumerable<StatementSyntax> lines)
    {
        if (statements is [BlockSyntax block, var exit] && IsPlainExit(exit))
        {
            return MoveInto(block, exit);
        }

        if (statements is [BlockSyntax complete, EmptyStatementSyntax semicolon])
        {
            return complete.WithTrailingTrivia(complete.GetTrailingTrivia()
                .AddRange(semicolon.GetLeadingTrivia())
                .AddRange(semicolon.GetTrailingTrivia()));
        }

        var openBrace = SyntaxFactory.Token(
            leading: SyntaxFactory.TriviaList(SyntaxFactory.ElasticMarker),
            SyntaxKind.OpenBraceToken,
            trailing: SyntaxFactory.TriviaList(SyntaxFactory.ElasticCarriageReturnLineFeed));
        var closeBrace = SyntaxFactory.Token(SyntaxKind.CloseBraceToken);
        return SyntaxFactory.Block(openBrace, SyntaxFactory.List(lines), closeBrace);
    }

    /// <summary>
    /// The formatter moves the continuation lines of a statement as far as its first line, so
    /// a statement that shared its line needs the indentation that those lines relate to.
    /// </summary>
    private static StatementSyntax OnOwnLine(StatementSyntax statement, StatementSyntax original, SourceText text, int tabSize)
    {
        if (!statement.HasLeadingTrivia)
        {
            var indentation = ContinuationBase(original, text, tabSize);
            statement = statement.WithLeadingTrivia(SyntaxFactory.Whitespace(indentation));
        }

        return GeneratedSyntaxFormatter.WithLineEnd(statement);
    }

    /// <summary>
    /// Continuation lines are either aligned with the statement itself or indented from the
    /// start of the line that it's on.
    /// </summary>
    private static string ContinuationBase(StatementSyntax statement, SourceText text, int tabSize)
    {
        var before = TextBefore(statement.GetFirstToken(), text);
        var aligned = string.Concat(before.Select(character => character == '\t' ? '\t' : ' '));
        var column = Width(aligned, tabSize);
        var isAligned = statement.DescendantTokens()
            .Skip(1)
            .Select(token => TextBefore(token, text))
            .Where(string.IsNullOrWhiteSpace)
            .All(indentation => Width(indentation, tabSize) >= column);
        if (isAligned)
        {
            return aligned;
        }

        return string.Concat(before.TakeWhile(char.IsWhiteSpace));
    }

    private static string TextBefore(SyntaxToken token, SourceText text)
    {
        var line = text.Lines.GetLineFromPosition(token.SpanStart);
        return text.ToString(TextSpan.FromBounds(line.Start, token.SpanStart));
    }

    private static int Width(string indentation, int tabSize) =>
        indentation.Aggregate(0, (column, character) => character == '\t' ? column + tabSize - column % tabSize : column + 1);

    // Exits that name and evaluate nothing mean the same inside the block as after it.
    private static bool IsPlainExit(StatementSyntax statement) =>
        statement is BreakStatementSyntax or ContinueStatementSyntax or ReturnStatementSyntax { Expression: null };

    private static BlockSyntax MoveInto(BlockSyntax block, StatementSyntax exit)
    {
        var oldBrace = block.CloseBraceToken;
        SyntaxTriviaList[] gaps = [oldBrace.LeadingTrivia, oldBrace.TrailingTrivia, exit.GetLeadingTrivia()];
        var comments = gaps.Where(HasComment).SelectMany(gap => gap);
        var leading = SyntaxFactory.TriviaList(SyntaxFactory.ElasticMarker).AddRange(comments);
        return block
            .AddStatements(exit.WithLeadingTrivia(leading))
            .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken));
    }

    private static bool HasComment(SyntaxTriviaList trivia) =>
        trivia.Any(item => !item.IsKind(SyntaxKind.WhitespaceTrivia) && !item.IsKind(SyntaxKind.EndOfLineTrivia));
}
