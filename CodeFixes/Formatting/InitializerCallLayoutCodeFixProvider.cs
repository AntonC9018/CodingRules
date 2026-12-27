using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace CodingRules;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(InitializerCallLayoutCodeFixProvider)), Shared]
public sealed class InitializerCallLayoutCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(
        DiagnosticIds.InitializerMemberLayout, DiagnosticIds.SoleConstructorArgumentLayout,
        DiagnosticIds.ChoppedArgumentLayout);

    // Revalidate against each preceding edit, rather than merging independently
    // safe changes whose combined formatting has never been checked.
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
    {
        var baseline = await CallerValues.CaptureAsync(document, context.CancellationToken).ConfigureAwait(false);
        if (baseline is null)
        {
            return document;
        }

        foreach (var diagnostic in diagnostics.OrderByDescending(item => item.Location.SourceSpan.Start))
        {
            var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            var node = root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent;
            if (node is InitializerExpressionSyntax or ArgumentListSyntax)
                document = await ApplyAsync(document, node, baseline, context.CancellationToken).ConfigureAwait(false);
        }
        return document;
    });

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var node = root?.FindToken(context.Span.Start).Parent;
        if (node is not (InitializerExpressionSyntax or ArgumentListSyntax)) return;
        var changed = await ApplyAsync(context.Document, node, baseline: null, context.CancellationToken)
            .ConfigureAwait(false);
        if (ReferenceEquals(changed, context.Document)) return;
        context.RegisterCodeFix(CodeAction.Create("Apply initializer call layout",
            _ => Task.FromResult(changed), nameof(InitializerCallLayoutCodeFixProvider)), context.Diagnostics);
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        SyntaxNode node,
        CallerValues? baseline,
        CancellationToken token)
    {
        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        var newline = await GeneratedSyntaxFormatter.NewLineAsync(document, token).ConfigureAwait(false);
        var changes = InitializerCallLayoutAnalyzer.GetChanges(node, text, newline, out _);
        if (changes.IsEmpty) return document;
        var changed = document.WithText(text.WithChanges(changes));
        var length = node.Span.Length + changes.Sum(change => (change.NewText?.Length ?? 0) - change.Span.Length);
        changed = await GeneratedSyntaxFormatter.FormatSpanAsync(changed, new TextSpan(node.SpanStart, length), document, token)
            .ConfigureAwait(false);
        return await CallerValues.ApplyIfPreservedAsync(original: document, candidate: changed, baseline, token)
            .ConfigureAwait(false);
    }
}
