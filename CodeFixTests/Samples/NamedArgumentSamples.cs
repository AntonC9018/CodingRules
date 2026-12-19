namespace CodingRules;

internal static class NamedArgumentSamples
{
    public const string AllowOption = "allow_positional_arguments";

    /// <summary>Lists the one constructor of the sample that takes positional arguments.</summary>
    public static string AllowedConstructor(string assembly)
    {
        return assembly + "::M:ScheduleLib.Cli.RegisteredEdit.%23ctor(System.String,System.String)";
    }
}
