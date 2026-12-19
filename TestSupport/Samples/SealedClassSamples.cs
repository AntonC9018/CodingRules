using SourceGeneration.Testing;

namespace CodingRules;

internal static class SealedClassSamples
{
    public static TestCode Findings { get; } = TestCode.Create($$"""
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        namespace SealedClasses;

        // Neither a virtual method nor a derived class hides the finding.
        public class {{InterpolateDiagnostic("CalendarCommands", SealConcreteClassAnalyzer.Rule)}}
        {
            protected virtual void ConfigureServices(IServiceCollection services) => AppConfiguration.ConfigureServices(services);
            protected virtual Task<ICalendarSyncProvider> Connect(IServiceProvider services, BuiltGoogleCalendarConfig config, CancellationToken token)
                => GoogleCalendarSyncProvider.Connect(services, config, token);
        }

        public sealed class CalendarCommandTests : CalendarCommands
        {
            protected override void ConfigureServices(IServiceCollection services) { }
            protected override Task<ICalendarSyncProvider> Connect(IServiceProvider services, BuiltGoogleCalendarConfig config, CancellationToken token)
                => Task.FromResult<ICalendarSyncProvider>(new FakeProvider());
            private sealed class FakeProvider : ICalendarSyncProvider { }
        }

        public class {{InterpolateDiagnostic("Ordinary", SealConcreteClassAnalyzer.Rule)}}
        {
        }
        internal class {{InterpolateDiagnostic("GenericBase", SealConcreteClassAnalyzer.Rule)}}<T>
        {
        }
        internal sealed class GenericChild : GenericBase<int> { }
        public record {{InterpolateDiagnostic("ConcreteRecord", SealConcreteClassAnalyzer.Rule)}}(int Value);
        public class {{InterpolateDiagnostic("DomainException", SealConcreteClassAnalyzer.Rule)}} : Exception { }
        public class {{InterpolateDiagnostic("WithVirtualMember", SealConcreteClassAnalyzer.Rule)}} { public virtual void Run() { } }
        public class {{InterpolateDiagnostic("ImplementsExternalContract", SealConcreteClassAnalyzer.Rule)}} : IDisposable { public void Dispose() { } }

        // Inheritance alone is not the attribute exception.
        public class {{InterpolateDiagnostic("StandaloneAttribute", SealConcreteClassAnalyzer.Rule)}} : Attribute { }
        public class {{InterpolateDiagnostic("WrongTypeAttribute", SealConcreteClassAnalyzer.Rule)}} : Attribute
        {
            public WrongTypeAttribute(Type type) { }
        }
        public sealed class WrongTypeAttribute<T> : WrongTypeAttribute
        {
            public WrongTypeAttribute() : base(typeof(string)) { }
        }

        public interface IServiceCollection { }
        public interface ICalendarSyncProvider { }
        public sealed class BuiltGoogleCalendarConfig { }
        public static class AppConfiguration
        {
            public static void ConfigureServices(IServiceCollection services) { }
        }
        public static class GoogleCalendarSyncProvider
        {
            public static Task<ICalendarSyncProvider> Connect(IServiceProvider services, BuiltGoogleCalendarConfig config, CancellationToken token)
                => throw new NotImplementedException();
        }
        """);

    public const string Accepted = """
        using System;
        using System.Diagnostics.CodeAnalysis;
        using System.Runtime.InteropServices;

        namespace SealedClasses;

        public abstract class AbstractClass { }
        public static class StaticClass { }
        public sealed class SealedClass { }
        public abstract record AbstractRecord;
        public sealed record SealedRecord;
        public record struct ValueRecord;
        public struct ValueType { }
        public interface IContract { }
        public delegate void Callback();

        public class TypeAttribute : Attribute
        {
            public TypeAttribute(Type type) { }
        }
        public sealed class TypeAttribute<T> : TypeAttribute
        {
            public TypeAttribute() : base(typeof(T)) { }
        }

        public class PrimaryAttribute(Type type) : Attribute
        {
            public Type Type { get; } = type;
        }
        public sealed class PrimaryAttribute<T>() : PrimaryAttribute(typeof(T));

        [ComImport, Guid("1A894A19-2FCD-4F87-A5A2-83C64F9FA833")]
        public class ImportedComClass { }

        [SuppressMessage("Readability", "CR1400", Justification = "External framework requires a derivable class; contract reviewed manually.")]
        public class ReviewedExternalConstraint { }

        #pragma warning disable CR1400 // This integration deliberately supplies a framework base.
        public class ReviewedExtensionPoint { }
        #pragma warning restore CR1400
        """;
}
