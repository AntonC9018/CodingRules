using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ReturnDecisionFormattingTests
{
    [Fact]
    public async Task UsesConfiguredLineEndingOverExistingConvention()
    {
        var check = TestSpan.Create("Check()");
        var testCode = string.Concat(
            "class C\r\n",
            "{\r\n",
            "    bool Check() => true;\r\n",
            "\r\n",
            "    bool M(bool flag)\r\n",
            "    {\r\n",
            "        lock (new object())\r\n",
            "        {\r\n",
            "            return ", check, ";\r\n",
            "        }\r\n",
            "\r\n",
            "        return false;\r\n",
            "    }\r\n",
            "}\r\n");
        var fixedCode = string.Concat(
            "class C\r\n",
            "{\r\n",
            "    bool Check() => true;\r\n",
            "\r\n",
            "    bool M(bool flag)\r\n",
            "    {\r\n",
            "        lock (new object())\r\n",
            "        {\n",
            "            if (Check())\n",
            "            {\n",
            "                return true;\n",
            "            }\n",
            "\n",
            "            return false;\n",
            "        }\n",
            "\r\n",
            "        return false;\r\n",
            "    }\r\n",
            "}\r\n");

        await Fixes.For<NestedReturnDecisionAnalyzer, NestedReturnDecisionCodeFixProvider>(Projects.CSharp12)
            .WithEditorConfig("root = true\n\n[*]\nend_of_line = lf\n")
            .WithSource(testCode)
            .ExpectDiagnostic(NestedReturnDecisionAnalyzer.BooleanRule, check)
            .WithFixedCode(fixedCode)
            .RunAsync();
    }

    [Theory]
    [InlineData("\r\n", "lf", "\n")]
    [InlineData("\n", "crlf", "\r\n")]
    [InlineData("\r\n", "cr", "\r")]
    public async Task UsesConfiguredLineEndingForMinimalNestedReturn(
        string existingEndOfLine,
        string setting,
        string generatedEndOfLine)
    {
        await VerifyMinimalNestedReturnAsync(
            existingEndOfLine: existingEndOfLine,
            setting: setting,
            generatedEndOfLine: generatedEndOfLine);
    }

    [Theory]
    [InlineData("\n", null)]
    [InlineData("\r\n", null)]
    [InlineData("\r\n", "unset")]
    [InlineData("\r\n", "invalid")]
    public async Task PreservesDocumentLineEndingWithoutValidConfiguration(
        string existingEndOfLine,
        string? setting)
    {
        await VerifyMinimalNestedReturnAsync(
            existingEndOfLine: existingEndOfLine,
            setting: setting,
            generatedEndOfLine: existingEndOfLine);
    }

    private static async Task VerifyMinimalNestedReturnAsync(
        string existingEndOfLine,
        string? setting,
        string generatedEndOfLine)
    {
        var condition = TestSpan.Create("flag == true");
        var prefix = string.Concat(
            "class C", existingEndOfLine,
            "{", existingEndOfLine,
            "    bool M(bool flag)", existingEndOfLine,
            "    {", existingEndOfLine,
            "        lock (new object())", existingEndOfLine);
        var suffix = string.Concat(
            str0: "    }", str1: existingEndOfLine,
            str2: "}", str3: existingEndOfLine);
        var originalBlock = string.Concat(
            "        {", existingEndOfLine,
            "            return ", condition, ";", existingEndOfLine,
            "        }", existingEndOfLine);
        var fixedBlock = string.Concat(
            "        {", generatedEndOfLine,
            "            if (flag == true)", generatedEndOfLine,
            "            {", generatedEndOfLine,
            "                return true;", generatedEndOfLine,
            "            }", generatedEndOfLine,
            generatedEndOfLine,
            "            return false;", generatedEndOfLine,
            "        }", generatedEndOfLine);
        var testCode = string.Concat(str0: prefix, str1: originalBlock, str2: suffix);
        var fixedCode = string.Concat(str0: prefix, str1: fixedBlock, str2: suffix);
        var test = Fixes.For<NestedReturnDecisionAnalyzer, NestedReturnDecisionCodeFixProvider>(Projects.CSharp12)
            .WithSource(testCode)
            .ExpectDiagnostic(NestedReturnDecisionAnalyzer.BooleanRule, condition)
            .WithFixedCode(fixedCode);
        if (setting is not null)
        {
            test = test.WithEditorConfig($"root = true\n\n[*]\nend_of_line = {setting}\n");
        }

        await test.RunAsync();
    }
}
