using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodingRules;

internal static class ExpressionBodies
{
    /// <param name="body">A lambda with an expression body, or an arrow clause.</param>
    public static bool DiscardsValue(SyntaxNode body, SemanticModel model)
    {
        var symbol = body is ArrowExpressionClauseSyntax { Parent: { } member }
            ? model.GetDeclaredSymbol(member)
            : model.GetSymbolInfo(body).Symbol;
        return symbol is IMethodSymbol method && ReturnsNoValue(method);
    }

    // An async method returns a value only through a generic task type.
    public static bool ReturnsNoValue(IMethodSymbol method) => method.ReturnsVoid
        || method is { IsAsync: true, ReturnType: INamedTypeSymbol { Arity: 0 } };
}
