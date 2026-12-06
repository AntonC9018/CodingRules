namespace CodingRules;

internal static class ConsumerFixture
{
    /// <summary>Reads a file which the test project copies to its output.</summary>
    public static string Read(string directory, string file)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, directory, file));
    }
}
