using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ag1.Analyzers;

/// <summary>
/// AG1001: a [SingleUse] type must be a sealed, non-record class with only private constructors, not cloneable,
/// not [Serializable], and never named in a [JsonSerializable] attribute.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SingleUseTypeShapeAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.SingleUseTypeShape);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            KnownTypes known = KnownTypes.Create(start.Compilation);
            if (known.SingleUse is not null)
            {
                start.RegisterSymbolAction(symbolContext => AnalyzeType(symbolContext, known), SymbolKind.NamedType);
            }
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, KnownTypes known)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        ReportSerializableContexts(context, type, known);
        if (!known.IsSingleUse(type))
        {
            return;
        }

        if (type.TypeKind != TypeKind.Class)
        {
            Report(context, type, "is not a class");
            return;
        }

        if (type.IsRecord)
        {
            Report(context, type, "is a record, which can be copied with a 'with' expression");
        }

        if (!type.IsSealed || type.IsAbstract)
        {
            Report(context, type, "is not sealed");
        }

        foreach (IMethodSymbol constructor in type.InstanceConstructors)
        {
            if (constructor.DeclaredAccessibility != Accessibility.Private)
            {
                Report(context, type, "has a constructor that is not private");
                break;
            }
        }

        if (known.Cloneable is not null && type.AllInterfaces.Contains(known.Cloneable, SymbolEqualityComparer.Default))
        {
            Report(context, type, "implements ICloneable");
        }

        if (type.IsSerializable)
        {
            Report(context, type, "is [Serializable]");
        }
    }

    /// <summary>Reports <c>[JsonSerializable(typeof(X))]</c> on any type when X is, or contains, a single-use type.</summary>
    private static void ReportSerializableContexts(SymbolAnalysisContext context, INamedTypeSymbol type, KnownTypes known)
    {
        if (known.JsonSerializable is null)
        {
            return;
        }

        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, known.JsonSerializable)
                || attribute.ConstructorArguments.Length == 0
                || attribute.ConstructorArguments[0].Value is not ITypeSymbol serialized
                || KnownTypes.FindMarked(serialized, known.SingleUse) is not { } singleUse)
            {
                continue;
            }

            Location location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                ?? type.Locations[0];
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.SingleUseTypeShape,
                location,
                singleUse.Name,
                "is named in a [JsonSerializable] attribute"));
        }
    }

    private static void Report(SymbolAnalysisContext context, INamedTypeSymbol type, string problem) =>
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.SingleUseTypeShape, type.Locations[0], type.Name, problem));
}
