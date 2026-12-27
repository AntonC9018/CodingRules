using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodingRules;

internal sealed class CallerValues
{
    private readonly ImmutableArray<CallerArgumentValue> values;

    private CallerValues(ImmutableArray<CallerArgumentValue> values) => this.values = values;

    public static async Task<CallerValues?> CaptureAsync(Document document, CancellationToken token)
    {
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (model is null || root is null)
        {
            return null;
        }

        var collector = new CallerValueCollector();
        // Scan operation roots across the whole file: observers can enclose the
        // edit or occur in later members. Walking also includes implicit calls
        // (for example collection Add), indexers and attribute constructors.
        foreach (var node in root.DescendantNodesAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (model.GetOperation(node, token) is { Parent: null } operation)
            {
                collector.Visit(operation);
            }
        }

        if (collector.UnknownValue)
        {
            return null;
        }

        return new CallerValues(collector.Values.ToImmutable());
    }

    public static async Task<Document> ApplyIfPreservedAsync(
        Document original,
        Document candidate,
        CallerValues? baseline,
        CancellationToken token)
    {
        var before = baseline ?? await CaptureAsync(original, token).ConfigureAwait(false);
        if (before is null)
        {
            return original;
        }

        return await before.KeepIfPreservedAsync(original: original, candidate: candidate, token)
            .ConfigureAwait(false);
    }

    private async Task<Document> KeepIfPreservedAsync(
        Document original,
        Document candidate,
        CancellationToken token)
    {
        if (values.IsEmpty)
        {
            return candidate;
        }

        // Start from source text so validation observes compiler values for the
        // final saved layout, including indentation introduced by the formatter.
        var text = await candidate.GetTextAsync(token).ConfigureAwait(false);
        var saved = original.WithText(text);
        var after = await CaptureAsync(saved, token).ConfigureAwait(false);
        if (after is null)
        {
            return original;
        }

        if (!values.SequenceEqual(after.values))
        {
            return original;
        }

        return saved;
    }

    private static bool HasCallerInfoAttribute(IParameterSymbol parameter)
    {
        foreach (var attribute in parameter.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass is null)
            {
                continue;
            }

            var namespaceName = attributeClass.ContainingNamespace.ToDisplayString();
            if (namespaceName != "System.Runtime.CompilerServices")
            {
                continue;
            }

            if (attributeClass.Name is "CallerArgumentExpressionAttribute"
                or "CallerLineNumberAttribute"
                or "CallerMemberNameAttribute"
                or "CallerFilePathAttribute")
            {
                return true;
            }
        }

        return false;
    }

    private readonly record struct CallerArgumentValue(int Parameter, object? Value);

    private sealed class CallerValueCollector : OperationWalker
    {
        public ImmutableArray<CallerArgumentValue>.Builder Values { get; } =
            ImmutableArray.CreateBuilder<CallerArgumentValue>();
        public bool UnknownValue { get; private set; }

        public override void VisitArgument(IArgumentOperation operation)
        {
            Record(operation);
            base.VisitArgument(operation);
        }

        private void Record(IArgumentOperation operation)
        {
            if (!operation.IsImplicit || operation.Parameter is not { } parameter)
            {
                return;
            }

            if (!HasCallerInfoAttribute(parameter))
            {
                return;
            }

            var value = operation.Value;
            while (!value.ConstantValue.HasValue && value is IConversionOperation conversion)
            {
                value = conversion.Operand;
            }

            if (!value.ConstantValue.HasValue)
            {
                UnknownValue = true;
                return;
            }

            Values.Add(new CallerArgumentValue(parameter.Ordinal, value.ConstantValue.Value));
        }
    }
}
