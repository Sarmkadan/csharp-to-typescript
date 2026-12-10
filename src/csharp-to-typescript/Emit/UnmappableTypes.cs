using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Emit;

/// <summary>
/// Detects member types that can never be written as a TypeScript type expression: pointers, function pointers and
/// types that failed to resolve. Such members are left out of the output and reported as CSTS001.
/// </summary>
internal static class UnmappableTypes
{
    /// <summary>
    /// Returns why <paramref name="type"/> cannot be emitted, or <c>null</c> when it can. Array elements, generic type
    /// arguments and tuple elements are searched recursively, so <c>List&lt;int*&gt;</c>-like nesting is caught too; the
    /// first offending part decides the reason.
    /// </summary>
    /// <param name="type">Type of a property or field.</param>
    /// <returns>Human-readable reason for the diagnostic, or <c>null</c>.</returns>
    public static string? Reason(ITypeSymbol type)
    {
        // IErrorTypeSymbol is an INamedTypeSymbol, so it must be tested before the named-type branch.
        if (type is IErrorTypeSymbol)
        {
            return "type could not be resolved";
        }

        if (type is IPointerTypeSymbol)
        {
            return "pointer types cannot be mapped";
        }

        if (type is IFunctionPointerTypeSymbol)
        {
            return "function pointer types cannot be mapped";
        }

        if (type is IArrayTypeSymbol array)
        {
            return Reason(array.ElementType);
        }

        if (type is INamedTypeSymbol named)
        {
            foreach (var argument in named.TypeArguments)
            {
                var reason = Reason(argument);
                if (reason is not null)
                {
                    return reason;
                }
            }
        }

        return null;
    }
}
