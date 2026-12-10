using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Emit;

/// <summary>
/// Single source of truth for the TypeScript name of a C# type. The declaration side and every reference side must
/// resolve names through here, otherwise a renamed type is declared under one name and referenced under another.
/// </summary>
internal static class TypeScriptNames
{
    /// <summary>
    /// Returns the <c>Name</c> argument of <c>[TypeScriptExport]</c> when it is set and non-empty, otherwise the C# name
    /// (<see cref="ISymbol.Name"/>). Types without an export attribute always get the C# name.
    /// </summary>
    /// <param name="type">The type to name.</param>
    public static string For(ITypeSymbol type) =>
        type is INamedTypeSymbol named && ExportAttributeInfo.TryGet(named)?.Name is { Length: > 0 } name
            ? name
            : type.Name;
}
