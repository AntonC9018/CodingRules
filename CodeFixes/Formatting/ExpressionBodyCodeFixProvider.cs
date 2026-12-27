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

// Independently implemented for the packaged multiline-expression policy.
// Do not ship the upstream common fixer alongside this provider: CLI hosts can
// omit suppressors and would still offer its unsafe RCS1016 conversions.
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ExpressionBodyCodeFixProvider)), Shared]
public sealed class ExpressionBodyCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("RCS1016");

    // A CLI can supply no equivalence key when its first diagnostic is unsafe.
    // Process each document directly so that safe diagnostics are still fixed.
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
            document = await ChangeAsync(document, diagnostic.Location.SourceSpan.Start, baseline, context.CancellationToken)
                .ConfigureAwait(false);
        }
        return document;
    });

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var changed = await ChangeAsync(context.Document, context.Span.Start, baseline: null, context.CancellationToken)
            .ConfigureAwait(false);
        if (ReferenceEquals(changed, context.Document)) return;
        context.RegisterCodeFix(CodeAction.Create("Use block body",
            _ => Task.FromResult(changed),
            "RCS1016.UseBlockBody"), context.Diagnostics);
    }

    private static async Task<Document> ChangeAsync(
        Document document,
        int position,
        CallerValues? baseline,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null) return document;
        var arrow = root.FindToken(position).Parent as ArrowExpressionClauseSyntax;
        if (arrow?.Parent is not { } declaration) return document;
        if (declaration.ContainsDiagnostics || arrow.ContainsDirectives) return document;
        if (UnsafeExpressionBodySuppressor.HasUnsafeArrowTrivia(arrow)) return document;
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model is null) return document;
        if (UnsafeExpressionBodySuppressor.HasUnsupportedAsyncReturn(arrow, model, cancellationToken)) return document;
        var symbol = model.GetDeclaredSymbol(declaration, cancellationToken);
        if (symbol is null) return document;
        var semicolon = declaration.GetLastToken();
        if (!semicolon.IsKind(SyntaxKind.SemicolonToken)) return document;

        var expression = await IndentExpressionAsync(document, arrow, cancellationToken).ConfigureAwait(false);
        var statement = CreateStatement(expression, symbol, semicolon);
        var block = SyntaxFactory.Block(statement);
        SyntaxNode? replacement = declaration switch
        {
            MethodDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            LocalFunctionStatementSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            AccessorDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            ConstructorDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            DestructorDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            OperatorDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            ConversionOperatorDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            PropertyDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default)
                .WithAccessorList(Getter(block)),
            IndexerDeclarationSyntax node => node.WithExpressionBody(null).WithSemicolonToken(default)
                .WithAccessorList(Getter(block)),
            _ => null,
        };
        if (replacement is null) return document;
        var changedRoot = root.ReplaceNode(declaration, replacement.WithAdditionalAnnotations(Formatter.Annotation));
        var formatted = await GeneratedSyntaxFormatter.FormatAsync(document.WithSyntaxRoot(changedRoot), document, cancellationToken)
            .ConfigureAwait(false);
        return await CallerValues.ApplyIfPreservedAsync(original: document, candidate: formatted, baseline, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<ExpressionSyntax> IndentExpressionAsync(Document document, ArrowExpressionClauseSyntax arrow,
        CancellationToken cancellationToken)
    {
        var options = await document.GetOptionsAsync(cancellationToken).ConfigureAwait(false);
        var language = document.Project.Language;
        var tabSize = options.GetOption(FormattingOptions.TabSize, language);
        var indentSize = options.GetOption(FormattingOptions.IndentationSize, language);
        var useTabs = options.GetOption(FormattingOptions.UseTabs, language);
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var levels = arrow.Parent is PropertyDeclarationSyntax or IndexerDeclarationSyntax ? 2 : 1;
        var delta = LineIndent(arrow.Parent!.SpanStart) + levels * indentSize - LineIndent(arrow.Expression.SpanStart);

        // Change only trivia before line-start tokens. Literal token text and
        // interpolated-string contents must keep their original bytes.
        var tokens = arrow.Expression.DescendantTokens().Where(token =>
            !token.Parent!.AncestorsAndSelf().OfType<InterpolatedStringExpressionSyntax>().Any());
        return arrow.Expression.ReplaceTokens(tokens, (original, rewritten) =>
        {
            var leading = IndentTrivia(original.LeadingTrivia);
            var line = text.Lines.GetLineFromPosition(original.SpanStart);
            if (original.SpanStart == line.Start)
                leading = leading.Add(Indentation(delta));
            return rewritten.WithLeadingTrivia(leading).WithTrailingTrivia(IndentTrivia(original.TrailingTrivia));
        });

        SyntaxTriviaList IndentTrivia(SyntaxTriviaList trivia) => SyntaxFactory.TriviaList(trivia.Select(item =>
        {
            if (!item.IsKind(SyntaxKind.WhitespaceTrivia)) return item;
            if (item.SpanStart != text.Lines.GetLineFromPosition(item.SpanStart).Start) return item;
            return Indentation(LineIndent(item.Span.End) + delta);
        }));

        SyntaxTrivia Indentation(int width)
        {
            width = Math.Max(0, width);
            var indentation = useTabs ? new string('\t', width / tabSize) + new string(' ', width % tabSize)
                : new string(' ', width);
            return SyntaxFactory.Whitespace(indentation);
        }

        int LineIndent(int position)
        {
            var line = text.Lines.GetLineFromPosition(position);
            var prefix = text.ToString(TextSpan.FromBounds(line.Start, position)).TakeWhile(char.IsWhiteSpace);
            var width = 0;
            foreach (var character in prefix)
                width = character == '\t' ? width + tabSize - width % tabSize : width + 1;
            return width;
        }
    }

    private static StatementSyntax CreateStatement(ExpressionSyntax expression, ISymbol symbol, SyntaxToken semicolon)
    {
        if (expression is ThrowExpressionSyntax throwing)
            return SyntaxFactory.ThrowStatement(throwing.Expression).WithThrowKeyword(throwing.ThrowKeyword)
                .WithSemicolonToken(semicolon);
        if (symbol is IMethodSymbol method)
        {
            if (method.ReturnsVoid) return SyntaxFactory.ExpressionStatement(expression).WithSemicolonToken(semicolon);
            // The shared safety check limits non-void async returns to the four
            // framework Task/ValueTask contracts; only the generic pair returns a value.
            if (method.IsAsync && method.ReturnType is INamedTypeSymbol { Arity: 0 })
                return SyntaxFactory.ExpressionStatement(expression).WithSemicolonToken(semicolon);
        }
        return SyntaxFactory.ReturnStatement(expression).WithSemicolonToken(semicolon);
    }

    private static AccessorListSyntax Getter(BlockSyntax block) => SyntaxFactory.AccessorList(
        SyntaxFactory.SingletonList(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(block)));
}
