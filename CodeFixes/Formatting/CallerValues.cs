using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodingRules;

internal static class CallerValues
{
    public static async Task<Document> ApplyIfPreservedAsync(
        Document original,
        Document candidate,
        CancellationToken token)
    {
        // Start from source text so validation observes compiler values for the
        // final saved layout, including indentation introduced by the formatter.
        var text = await candidate.GetTextAsync(token).ConfigureAwait(false);
        var saved = original.WithText(text);
        var before = await CollectAsync(original, token).ConfigureAwait(false);
        var after = await CollectAsync(saved, token).ConfigureAwait(false);
        if (before is null || after is null)
        {
            return original;
        }

        if (!before.SequenceEqual(after))
        {
            return original;
        }

        return saved;
    }

    private static async Task<List<CallerArgumentValue>?> CollectAsync(Document document, CancellationToken token)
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

        return collector.Values;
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
        public List<CallerArgumentValue> Values { get; } = new();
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
