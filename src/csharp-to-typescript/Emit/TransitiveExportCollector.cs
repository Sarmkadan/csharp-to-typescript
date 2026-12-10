using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Emit;

/// <summary>
/// Expands the explicitly annotated export roots with every user type they reach through public instance members
/// and base types, so nested DTOs and enums are emitted even when they carry no <c>[TypeScriptExport]</c> attribute.
/// </summary>
public sealed class TransitiveExportCollector
{
    private readonly ITypeMapper _mapper;

    /// <summary>Initializes a new collector.</summary>
    /// <param name="mapper">Mapper deciding which referenced types are user types that require export.</param>
    public TransitiveExportCollector(ITypeMapper mapper)
    {
        _mapper = mapper ?? throw new System.ArgumentNullException(nameof(mapper));
    }

    /// <summary>
    /// Open generic definitions found during the last <see cref="Collect"/> call. They cannot be emitted as a single
    /// TypeScript declaration, so the generator reports them as CSTS001 instead.
    /// </summary>
    public IReadOnlyList<INamedTypeSymbol> Unsupported { get; private set; } = System.Array.Empty<INamedTypeSymbol>();

    /// <summary>
    /// Public members left out of the output by the last <see cref="Collect"/> call because their type cannot be mapped
    /// (pointer, function pointer or unresolved). The generator reports each one as CSTS001. Members marked
    /// <c>[TypeScriptIgnore]</c> are not listed, since the author already opted them out.
    /// </summary>
    public IReadOnlyList<SkippedMember> Skipped { get; private set; } = System.Array.Empty<SkippedMember>();

    /// <summary>A public member that was left out of the output, and why.</summary>
    /// <param name="Owner">Type that declares the member.</param>
    /// <param name="Member">The skipped property or field.</param>
    /// <param name="Reason">Why the member cannot be mapped, e.g. <c>pointer types cannot be mapped</c>.</param>
    public sealed record SkippedMember(INamedTypeSymbol Owner, ISymbol Member, string Reason);

    /// <summary>
    /// Returns <paramref name="roots"/> followed by every user type reachable from them, in breadth-first discovery order.
    /// Duplicates and open generic definitions are excluded; the latter are listed in <see cref="Unsupported"/>.
    /// Members whose type cannot be mapped are skipped and listed in <see cref="Skipped"/>.
    /// </summary>
    /// <param name="roots">Explicitly annotated root types, in input order.</param>
    /// <returns>Deterministic list of types to emit.</returns>
    public IReadOnlyList<INamedTypeSymbol> Collect(IEnumerable<INamedTypeSymbol> roots)
    {
        var result = new List<INamedTypeSymbol>();
        var unsupported = new List<INamedTypeSymbol>();
        var skipped = new List<SkippedMember>();
        var visited = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var queue = new Queue<INamedTypeSymbol>();

        // Every root is admitted before any walk starts, so discovered types always follow all roots.
        bool Admit(INamedTypeSymbol type)
        {
            if (!visited.Add(type))
            {
                return false;
            }

            if (IsOpenGeneric(type))
            {
                unsupported.Add(type);
                return false;
            }

            result.Add(type);
            return true;
        }

        void Discover(ITypeSymbol type)
        {
            foreach (var found in ReferencedUserTypes(type))
            {
                if (Admit(found))
                {
                    queue.Enqueue(found);
                }
            }
        }

        foreach (var root in roots)
        {
            if (Admit(root))
            {
                queue.Enqueue(root);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            foreach (var member in current.GetMembers())
            {
                if (!IsExportableMember(member, out var unmappable))
                {
                    if (unmappable is not null)
                    {
                        skipped.Add(new SkippedMember(current, member, unmappable));
                    }

                    continue;
                }

                var memberType = member is IPropertySymbol property ? property.Type : ((IFieldSymbol)member).Type;
                Discover(memberType);
            }

            if (current.BaseType is { } baseType)
            {
                Discover(baseType);
            }

            // Interfaces have no BaseType; their inherited members come from the base interfaces.
            if (current.TypeKind == TypeKind.Interface)
            {
                foreach (var baseInterface in current.Interfaces)
                {
                    Discover(baseInterface);
                }
            }
        }

        Unsupported = unsupported;
        Skipped = skipped;
        return result;
    }

    /// <summary>
    /// Yields the user types referenced by <paramref name="type"/>, including <paramref name="type"/> itself. Arrays,
    /// tuples, <c>Nullable&lt;T&gt;</c> and framework generics are looked through, so <c>Foo?</c>, <c>Foo[]</c>,
    /// <c>List&lt;Foo&gt;</c> and <c>(Foo, int)</c> all yield <c>Foo</c>.
    /// </summary>
    /// <remarks>
    /// Not built on <see cref="ITypeMapper.GetReferencedUserTypes"/>, which yields only nested type arguments and
    /// would miss a plain <c>Foo</c> member. Export decisions still come from <see cref="ITypeMapper.RequiresExport"/>.
    /// </remarks>
    private IEnumerable<INamedTypeSymbol> ReferencedUserTypes(ITypeSymbol type)
    {
        IEnumerable<ITypeSymbol> children;

        switch (type)
        {
            case IArrayTypeSymbol array:
                children = new[] { array.ElementType };
                break;

            case INamedTypeSymbol { IsTupleType: true } tuple:
                children = tuple.TupleElements.Select(element => element.Type);
                break;

            case INamedTypeSymbol named:
                // Nullable<T> is transparent, so only its wrapped type can be a user type.
                if (named.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T && _mapper.RequiresExport(named))
                {
                    yield return named;
                }

                children = named.TypeArguments;
                break;

            default:
                yield break;
        }

        foreach (var child in children)
        {
            foreach (var found in ReferencedUserTypes(child))
            {
                yield return found;
            }
        }
    }

    /// <summary>
    /// Mirrors the member selection used by the emitter: public, non-static, non-indexer, non-const, not implicitly declared
    /// and not marked <c>[TypeScriptIgnore]</c>. A member that is otherwise selected but whose type cannot be mapped returns
    /// <c>false</c> with <paramref name="unmappable"/> set to the reason; every other rejection leaves it <c>null</c>.
    /// </summary>
    private static bool IsExportableMember(ISymbol member, out string? unmappable)
    {
        unmappable = null;

        if (member.IsImplicitlyDeclared || IsIgnored(member))
        {
            return false;
        }

        ITypeSymbol type;
        switch (member)
        {
            case IPropertySymbol property:
                if (property.IsStatic
                    || property.IsIndexer
                    || property.DeclaredAccessibility != Accessibility.Public
                    || property.GetMethod is not { DeclaredAccessibility: Accessibility.Public or Accessibility.NotApplicable })
                {
                    return false;
                }

                type = property.Type;
                break;

            case IFieldSymbol field:
                if (field.IsStatic || field.IsConst || field.DeclaredAccessibility != Accessibility.Public)
                {
                    return false;
                }

                type = field.Type;
                break;

            default:
                return false;
        }

        unmappable = UnmappableTypes.Reason(type);
        return unmappable is null;
    }

    private static bool IsIgnored(ISymbol member) =>
        member.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "CSharpToTypeScript.TypeScriptIgnoreAttribute");

    /// <summary>
    /// True for an unbound generic type or for the open definition of a generic type, e.g. <c>Box&lt;T&gt;</c> itself.
    /// </summary>
    private static bool IsOpenGeneric(INamedTypeSymbol type) =>
        type.IsUnboundGenericType || (type.IsDefinition && type.Arity > 0);
}
