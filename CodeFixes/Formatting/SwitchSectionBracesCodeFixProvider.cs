using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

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
        var changedRoot = root!.ReplaceNodes(sections, (_, section) =>
        {
            var block = ToBlock(section.Statements).WithAdditionalAnnotations(Formatter.Annotation);
            return section.WithStatements(SyntaxFactory.SingletonList<StatementSyntax>(block));
        });
        var changed = document.WithSyntaxRoot(changedRoot);
        return await GeneratedSyntaxFormatter.FormatAsync(changed, document, token).ConfigureAwait(false);
    }

    private static BlockSyntax ToBlock(SyntaxList<StatementSyntax> statements)
    {
        if (statements is [BlockSyntax block, var exit] && IsPlainExit(exit))
        {
            return MoveInto(block, exit);
        }

        return SyntaxFactory.Block(statements.Select(GeneratedSyntaxFormatter.WithLineEnd));
    }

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
