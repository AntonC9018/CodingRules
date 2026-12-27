using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodingRules;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(LeadingBooleanOperatorCodeFixProvider)), Shared]
public sealed class LeadingBooleanOperatorCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(DiagnosticIds.LeadingBooleanOperator);

    // Revalidate each edit against caller-information observers and process
    // documents directly so safe diagnostics are still fixed when another is withheld.
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
    {
        var baseline = await CallerValues.CaptureAsync(document, context.CancellationToken).ConfigureAwait(false);
        if (baseline is null)
        {
            return document;
        }

        foreach (var diagnostic in diagnostics.OrderByDescending(item => item.Location.SourceSpan.Start))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            document = await ApplyAsync(document, diagnostic.Location.SourceSpan.Start, baseline, context.CancellationToken)
                .ConfigureAwait(false);
        }

        return document;
    }, ImmutableArray.Create(
        FixAllScope.Document,
        FixAllScope.Project,
        FixAllScope.Solution,
        FixAllScope.ContainingMember,
        FixAllScope.ContainingType));

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var changed = await ApplyAsync(context.Document, context.Span.Start, baseline: null, context.CancellationToken)
            .ConfigureAwait(false);
        if (ReferenceEquals(changed, context.Document))
        {
            return;
        }

        context.RegisterCodeFix(CodeAction.Create(
            "Move Boolean operator to the continuation line",
            _ => Task.FromResult(changed),
            DiagnosticIds.LeadingBooleanOperator), context.Diagnostics);
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        int position,
        CallerValues? baseline,
        CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        var binary = root?.FindToken(position).Parent as BinaryExpressionSyntax;
        if (binary is null)
        {
            return document;
        }

        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        if (!LeadingBooleanOperatorAnalyzer.TryGetChange(binary, text, out var change))
        {
            return document;
        }

        var changed = document.WithText(text.WithChanges(change));
        return await CallerValues.ApplyIfPreservedAsync(original: document, candidate: changed, baseline, token)
            .ConfigureAwait(false);
    }
}
