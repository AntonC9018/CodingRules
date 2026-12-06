using Microsoft.CodeAnalysis;
using SourceGeneration.Testing;
using Xunit;

namespace CodingRules;

public sealed class ContractParameterAnalyzerTests : AnalyzerPolicyTests<ContractParameterAnalyzer>
{
    private static readonly RoslynTestProject Project = Projects.CSharp12.WithCompilationOptions(
        options => options.WithAllowUnsafe(true));

    protected override DiagnosticDescriptor Rule => ContractParameterAnalyzer.Rule;

    [Fact]
    public async Task ReportsOwnedContractsOnceAndAcceptsReviewedStaticAndExternalShapes()
    {
        var findings = ConsumerFixture.Read("ContractParameters", "Findings.cs");
        var outcome = await Analyzers.For<ContractParameterAnalyzer>(Project)
            .WithSource(findings)
            .WithAdditionalSource("Accepted.cs", ConsumerFixture.Read("ContractParameters", "Accepted.cs"))
            .ExpectDiagnostics(FindingMarkers.Read(findings))
            .RunAsync();

        Assert.Equal(4, outcome.Diagnostics.Length);
        Assert.All(outcome.Diagnostics, diagnostic => Assert.Contains("cohesive inputs", diagnostic.GetMessage()));
    }

    [Theory]
    [InlineData("interface C { void M(int a, int b, int c); }", 0)]
    [InlineData("interface C { void M(int a, int b, int c, System.Threading.CancellationToken cancellation); }", 0)]
    [InlineData("interface C { void M(int a, int b, int c, int d, System.Threading.CancellationToken cancellation); }", 1)]
    [InlineData("interface C { void M(System.Threading.CancellationToken cancellation, int a, int b, int c); }", 1)]
    [InlineData("interface C { void M(int a, int b, int c, ref System.Threading.CancellationToken cancellation); }", 1)]
    [InlineData("interface C { void M(int a, int b, int c, System.Threading.CancellationToken? cancellation); }", 1)]
    [InlineData("namespace Other { public struct CancellationToken { } } interface C { void M(int a, int b, int c, Other.CancellationToken cancellation); }", 1)]
    [InlineData("interface C { void M(int a, int b, int c, int d = 0); }", 1)]
    [InlineData("interface C { void M(int a, int b, int c, params int[] values); }", 1)]
    [InlineData("interface C { void M(int a, int b, params int[] values); }", 0)]
    [InlineData("interface C { void M<T>(in T a, ref T b, out T c, T d); }", 1)]
    [InlineData("abstract class C { private C(int a, int b, int c, int d) { } }", 1)]
    [InlineData("abstract record C(int A, int B, int Cc, int D);", 1)]
    [InlineData("abstract class C(int a, int b, int c);", 0)]
    [InlineData("record C(int A, int B, int Cc, int D);", 0)]
    [InlineData("record struct C(int A, int B, int Cc, int D);", 0)]
    [InlineData("class C { public virtual void M(int a, int b, int c) { } }", 0)]
    [InlineData("class C { public virtual void M(int a, int b, int c, int d, int e) { } }", 1)]
    [InlineData("abstract class C { protected abstract void M(int a, int b, int c, int d); }", 1)]
    [InlineData("delegate void C<T>(T a, T b, T c, T d);", 1)]
    [InlineData("interface C { static virtual void M(int a, int b, int c, int d) { } }", 1)]
    [InlineData("class Outer<T> { public class Nested { } } interface C { void M(Outer<int>.Nested a, int b, int c, int d); }", 1)]
    [InlineData("unsafe interface C { void M(delegate*<int, void> a, int b, int c, int d); }", 1)]
    [InlineData("unsafe interface C { void M(delegate*<int, int> a, int b, int c, int d); }", 1)]
    [InlineData("interface C { int this[int a, int b, int c, int d] { get; } }", 0)]
    public async Task CountsDeclaredSlotsAtFourWithinAcceptedCallableCategories(string source, int count)
    {
        var outcome = await Analyzers.For<ContractParameterAnalyzer>(Project)
            .WithSource(source)
            .ExpectDiagnosticCount(Rule, count)
            .RunAsync();

        if (count == 1)
        {
            var declarationCount = source.Contains("int e", StringComparison.Ordinal) ? 5 : 4;
            Assert.Contains($"the {declarationCount} parameters", outcome.Diagnostics[0].GetMessage());
        }
    }

    [Fact]
    public async Task OwnsLocalInheritedAndGenericContractsWithoutRepeatingImplementations()
    {
        var method = TestSpan.Create("M");

        await Analyzers.For<ContractParameterAnalyzer>(Project)
            .WithSource($$"""
                interface I<T> { void {{method}}(T a, T b, T c, T d); }
                interface IDerived : I<int> { }
                class C : IDerived { public virtual void M(int a, int b, int c, int d) { } }
                class D : C { public sealed override void M(int a, int b, int c, int d) { } }
                class E : I<string> { void I<string>.M(string a, string b, string c, string d) { } }
                """)
            .ExpectDiagnostic(Rule, method)
            .RunAsync();
    }

    [Fact]
    public async Task NewContractAndUnrelatedTryFormatSpellingAreStillOwned()
    {
        var baseMethod = TestSpan.Create("M");
        var newMethod = TestSpan.Create("M");
        var tryFormat = TestSpan.Create("TryFormat");

        await Analyzers.For<ContractParameterAnalyzer>(Project)
            .WithSource($$"""
                interface I { void {{baseMethod}}(int a, int b, int c, int d); }
                interface J : I { new void {{newMethod}}(int a, int b, int c, int d); }
                class C { public virtual void {{tryFormat}}(int a, int b, int c, int d) { } }
                """)
            .ExpectDiagnostic(Rule, baseMethod)
            .ExpectDiagnostic(Rule, newMethod)
            .ExpectDiagnostic(Rule, tryFormat)
            .RunAsync();
    }

    [Fact]
    public async Task ExternalMetadataContractIsExemptWhileLocalContractStillReports()
    {
        var external = Project.CompileReference("External", """
            public interface IExternal<T> { void M(T a, T b, T c, T d); }
            public abstract class ExternalBase { public abstract void N(int a, int b, int c, int d); }
            """);
        var own = TestSpan.Create("Own");

        await Analyzers.For<ContractParameterAnalyzer>(Project.WithReference(external))
            .WithSource($$"""
                interface ILocal { void {{own}}(int a, int b, int c, int d); }
                abstract class C : ExternalBase, IExternal<int>, ILocal
                {
                    public virtual void M(int a, int b, int c, int d) { }
                    public abstract override void N(int a, int b, int c, int d);
                    public virtual void Own(int a, int b, int c, int d) { }
                }
                """)
            .ExpectDiagnostic(Rule, own)
            .RunAsync();
    }

    [Fact]
    public async Task CallbacksAndOverloadFamiliesHaveNoIndependentCountFinding()
    {
        await Analyzers.For<ContractParameterAnalyzer>(Project)
            .WithSource("""
                class C
                {
                    public C(int a, int b, int c, int d) { }
                    public static void M(int a, int b, int c, string d) { }
                    public static void M(int a, int b, int c, int d) { }
                    public void N(int a, int b, int c, int d)
                    {
                        System.Action<int, int, int, int> lambda = (a, b, c, d) => { };
                        System.Action<int, int, int, int> anonymous = delegate(int a, int b, int c, int d) { };
                        void Local(int a, int b, int c, int d) { }
                        Local(a, b, c, d);
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task GeneratedOrSuppressedContractsDoNotMoveFindingsToImplementations()
    {
        await Analyzers.For<ContractParameterAnalyzer>(Project)
            .WithSource("""
                // <auto-generated/>
                interface IGenerated { void M(int a, int b, int c, int d); }
                """)
            .WithAdditionalSource("Owned.cs", """
                interface IOwned
                {
                #pragma warning disable CR1000
                    void N(int a, int b, int c, int d);
                #pragma warning restore CR1000
                }
                class C : IGenerated, IOwned
                {
                    public virtual void M(int a, int b, int c, int d) { }
                    public virtual void N(int a, int b, int c, int d) { }
                }
                """)
            .RunAsync();
    }

    [Theory]
    [InlineData("interface I { void M(Missing a, int b, int c, int d); }")]
    [InlineData("interface I { void M(System.Collections.Generic.List<Missing> a, int b, int c, int d); }")]
    [InlineData("class Outer<T> { public class Nested { } } interface I { void M(Outer<Missing>.Nested a, int b, int c, int d); }")]
    [InlineData("unsafe interface I { void M(delegate*<Missing, void> a, int b, int c, int d); }")]
    [InlineData("unsafe interface I { void M(delegate*<int, Missing> a, int b, int c, int d); }")]
    [InlineData("interface I { void M(int a, int b, int c, ); }")]
    public async Task SkipsInvalidSignatures(string source)
    {
        await Analyzers.For<ContractParameterAnalyzer>(Project)
            .AllowCompilerErrors()
            .WithSource(source)
            .RunAsync();
    }

    [Fact]
    public async Task ExplicitExternalDelegateMarkerDoesNotExemptOrdinaryOrLocallyOwnedContracts()
    {
        var locallyOwned = TestSpan.Create("LocallyOwned");
        var missingMember = TestSpan.Create("MissingMember");
        var ordinary = TestSpan.Create("Ordinary");
        var own = TestSpan.Create("Own");

        await Analyzers.For<ContractParameterAnalyzer>(Project.WithReference(typeof(ExternalSignatureAttribute).Assembly))
            .WithSource($$"""
                using CodingRules;
                class Local { }
                [ExternalSignature(typeof(System.Console), nameof(System.Console.WriteLine))]
                delegate void External(int a, int b, int c, int d);
                [ExternalSignature(typeof(Local), "M")]
                delegate void {{locallyOwned}}(int a, int b, int c, int d);
                [ExternalSignature(typeof(System.Console), " ")]
                delegate void {{missingMember}}(int a, int b, int c, int d);
                delegate void {{ordinary}}(int a, int b, int c, int d);
                interface I { void {{own}}(int a, int b, int c, int d); }
                """)
            .ExpectDiagnostic(Rule, locallyOwned)
            .ExpectDiagnostic(Rule, missingMember)
            .ExpectDiagnostic(Rule, ordinary)
            .ExpectDiagnostic(Rule, own)
            .RunAsync();
    }

    [Fact]
    public async Task SourceDeclaredExternalSignatureLookalikeDoesNotSuppressContractReview()
    {
        var stillOwned = TestSpan.Create("StillOwned");

        await Analyzers.For<ContractParameterAnalyzer>(Project.WithReference(typeof(ExternalSignatureAttribute).Assembly))
            .WithSource($$"""
                namespace CodingRules
                {
                    [System.AttributeUsage(System.AttributeTargets.Delegate)]
                    public sealed class ExternalSignatureAttribute : System.Attribute
                    {
                        public ExternalSignatureAttribute(System.Type type, string name) { }
                    }
                }
                [CodingRules.ExternalSignature(typeof(System.Console), "WriteLine")]
                delegate void {{stillOwned}}(int a, int b, int c, int d);
                """)
            .ExpectDiagnostic(Rule, stillOwned)
            .RunAsync();
    }

    protected override PolicyFinding Finding(string typeName)
    {
        var reported = TestSpan.Create("M");
        return new PolicyFinding($"interface {typeName} {{ void {reported}(int a, int b, int c, int d); }}", reported);
    }
}
