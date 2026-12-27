using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CodingRules;

/// <summary>
/// Framework methods whose arguments read clearly by position even though their
/// parameter names are informative: the old/new pair of <c>string.Replace</c>.
/// </summary>
internal static class PositionalFrameworkMethods
{
    public static ImmutableHashSet<IMethodSymbol> Collect(Compilation compilation) => compilation
        .GetSpecialType(SpecialType.System_String)
        .GetMembers("Replace")
        .OfType<IMethodSymbol>()
        .Where(IsPositional)
        .ToImmutableHashSet<IMethodSymbol>(SymbolEqualityComparer.Default);

    private static bool IsPositional(IMethodSymbol method)
    {
        var isPlainFrameworkMethod = !method.Locations.Any(location => location.IsInSource)
            && method.Arity == 0
            && method.Parameters.All(parameter => parameter.RefKind == RefKind.None)
            && FrameworkSymbols.IsPlatformAssembly(method.ContainingAssembly);
        if (!isPlainFrameworkMethod)
        {
            return false;
        }

        return IsStringReplace(method);
    }

    // Replace(char, char), Replace(string, string), Replace(string, string, StringComparison)
    // and Replace(string, string, bool, CultureInfo).
    private static bool IsStringReplace(IMethodSymbol method)
    {
        if (method.IsStatic || method.ReturnType.SpecialType != SpecialType.System_String)
        {
            return false;
        }

        var parameters = method.Parameters;
        return parameters.Length switch
        {
            2 => parameters.All(parameter => parameter.Type.SpecialType == SpecialType.System_Char)
                || StartsWithTwoStrings(parameters),
            3 => StartsWithTwoStrings(parameters) && IsStringComparison(parameters[2].Type),
            4 => StartsWithTwoStrings(parameters)
                && parameters[2].Type.SpecialType == SpecialType.System_Boolean
                && parameters[3].Type is INamedTypeSymbol { MetadataName: "CultureInfo" } culture
                && culture.ContainingNamespace.ToDisplayString() == "System.Globalization",
            _ => false,
        };
    }

    private static bool StartsWithTwoStrings(ImmutableArray<IParameterSymbol> parameters) =>
        parameters[0].Type.SpecialType == SpecialType.System_String
        && parameters[1].Type.SpecialType == SpecialType.System_String;

    private static bool IsStringComparison(ITypeSymbol type) => type.ToDisplayString() == "System.StringComparison";
}
