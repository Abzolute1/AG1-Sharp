using Microsoft.CodeAnalysis;

namespace Ag1.Analyzers;

/// <summary>The marker attributes and framework types the rules look for, resolved once per compilation.</summary>
internal sealed class KnownTypes
{
    private KnownTypes(Compilation compilation)
    {
        SingleUse = compilation.GetTypeByMetadataName("Ag1.Domain.Authority.SingleUseAttribute");
        Consumes = compilation.GetTypeByMetadataName("Ag1.Domain.Authority.ConsumesAttribute");
        TicketCustodian = compilation.GetTypeByMetadataName("Ag1.Domain.Authority.TicketCustodianAttribute");
        Secret = compilation.GetTypeByMetadataName("Ag1.Domain.Authority.SecretAttribute");
        JsonSerializable = compilation.GetTypeByMetadataName("System.Text.Json.Serialization.JsonSerializableAttribute");
        LoggerMessage = compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerMessageAttribute");
        Cloneable = compilation.GetTypeByMetadataName("System.ICloneable");
        Enumerable = compilation.GetTypeByMetadataName("System.Collections.IEnumerable");
    }

    public INamedTypeSymbol? SingleUse { get; }

    public INamedTypeSymbol? Consumes { get; }

    public INamedTypeSymbol? TicketCustodian { get; }

    public INamedTypeSymbol? Secret { get; }

    public INamedTypeSymbol? JsonSerializable { get; }

    public INamedTypeSymbol? LoggerMessage { get; }

    public INamedTypeSymbol? Cloneable { get; }

    public INamedTypeSymbol? Enumerable { get; }

    public static KnownTypes Create(Compilation compilation) => new(compilation);

    public static bool HasAttribute(ISymbol? symbol, INamedTypeSymbol? attribute)
    {
        if (symbol is null || attribute is null)
        {
            return false;
        }

        foreach (AttributeData data in symbol.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(data.AttributeClass, attribute))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsSingleUse(ITypeSymbol? type) => HasAttribute(type, SingleUse);

    public bool IsSecret(ITypeSymbol? type) => HasAttribute(type, Secret);

    public bool IsConsuming(ISymbol? methodOrParameter) =>
        HasAttribute(methodOrParameter, Consumes)
        || (methodOrParameter is IMethodSymbol { OverriddenMethod: { } overridden } && IsConsuming(overridden));

    /// <summary>Whether <paramref name="symbol"/> is declared in, or is, a type marked [TicketCustodian].</summary>
    public bool IsInCustodian(ISymbol? symbol)
    {
        for (ISymbol? current = symbol; current is not null; current = current.ContainingSymbol)
        {
            if (current is INamedTypeSymbol type && HasAttribute(type, TicketCustodian))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Finds a type carrying <paramref name="marker"/> anywhere inside <paramref name="type"/> (arrays, type arguments).</summary>
    public static ITypeSymbol? FindMarked(ITypeSymbol? type, INamedTypeSymbol? marker)
    {
        switch (type)
        {
            case null:
                return null;
            case IArrayTypeSymbol array:
                return FindMarked(array.ElementType, marker);
            case INamedTypeSymbol named:
                if (HasAttribute(named, marker))
                {
                    return named;
                }

                foreach (ITypeSymbol argument in named.TypeArguments)
                {
                    if (FindMarked(argument, marker) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            default:
                return null;
        }
    }
}
