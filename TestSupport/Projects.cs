using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SourceGeneration.Testing;

namespace CodingRules;

internal static class Projects
{
    public static RoslynTestProject Preview { get; } = RoslynTestProject.RunningPlatform
        .WithLanguageVersion(LanguageVersion.Preview)
        .WithNullable(NullableContextOptions.Enable);

    public static RoslynTestProject CSharp12 { get; } = Preview.WithLanguageVersion(LanguageVersion.CSharp12);

    /// <summary>Gets a project that can use the CodingRules attributes.</summary>
    public static RoslynTestProject WithAttributes { get; } = Preview.WithReference(
        typeof(AllowPositionalArgumentsAttribute).Assembly);
}
