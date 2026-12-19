using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis.CSharp;
using SourceGeneration.Testing;

namespace CodingRules.PackagedConsumers;

internal static class CodingRulesPackage
{
    public const string Id = "Anton.CodingRules";
    public const string Project = "Package/CodingRules.Package.csproj";

    public static ConsumerProject CSharp12 { get; } =
        ConsumerProject.Default.WithLanguageVersion(LanguageVersion.CSharp12);

    /// <summary>Starts a test that installs the package in a C# 12 project.</summary>
    public static AnalyzerPackageTestBuilder Test(
        [CallerFilePath] string callerFilePath = "",
        [CallerMemberName] string callerMemberName = "")
    {
        return AnalyzerPackageTestBuilder
            .For(Project, tester: null, callerFilePath, callerMemberName)
            .InProject(CSharp12);
    }
}
