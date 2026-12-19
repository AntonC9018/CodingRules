namespace CodingRules;

internal static class ExpectedSource
{
    /// <summary>Reads what a fix makes of a source, from <c>CodeFixTests/Expected</c>.</summary>
    public static string Read(string name)
    {
        return ConsumerFixture.Read("Expected", name + ".Fixed.cs.txt");
    }
}
