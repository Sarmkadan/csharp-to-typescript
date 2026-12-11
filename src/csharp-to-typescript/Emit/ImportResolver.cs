using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Emit;

/// <summary>
/// Computes the <c>import type</c> statements one output file needs for the types it references in other output files.
/// A reference is any name the emitter writes: a member type, an <c>extends</c> target, or a member inlined from a
/// non-exported base. Member selection mirrors <see cref="TypeScriptEmitter"/>, so an import is only emitted when the
/// file actually uses the name.
/// </summary>
public sealed class ImportResolver
{
    private readonly ITypeMapper _mapper;

    /// <summary>Initializes a new resolver.</summary>
    /// <param name="mapper">Mapper deciding which referenced types are user types that require export.</param>
    public ImportResolver(ITypeMapper mapper)
    {
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
    }

    /// <summary>
    /// Resolves the imports for one output file.
    /// </summary>
    /// <param name="sourcePath">Normalised output path of the file being emitted, e.g. <c>admin/types.ts</c>.</param>
    /// <param name="types">Types emitted into <paramref name="sourcePath"/>.</param>
    /// <param name="outputPaths">Output path of every type emitted in this run. A referenced type missing from it is ignored.</param>
    /// <returns>
    /// One <c>import type { ... } from "...";</c> line per source file, without a trailing newline, sorted by specifier.
    /// Names within a line are sorted ordinally and de-duplicated. A reference to a type declared with <c>Export = false</c>
    /// in another file is returned as <see cref="Result.Unimportable"/> and gets no import line.
    /// </returns>
    /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
    public Result Resolve(
        string sourcePath,
        IReadOnlyList<INamedTypeSymbol> types,
        IReadOnlyDictionary<INamedTypeSymbol, string> outputPaths)
    {
        if (sourcePath is null)
        {
            throw new ArgumentNullException(nameof(sourcePath));
        }

        if (types is null)
        {
            throw new ArgumentNullException(nameof(types));
        }

        if (outputPaths is null)
        {
            throw new ArgumentNullException(nameof(outputPaths));
        }

        var namesBySpecifier = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var unimportable = new List<UnimportableReference>();

        foreach (var type in types)
        {
            var referenced = new List<INamedTypeSymbol>();
            CollectReferences(type, referenced);

            var reported = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var target in referenced)
            {
                if (!outputPaths.TryGetValue(target, out var targetPath) || targetPath == sourcePath)
                {
                    continue;
                }

                if (ExportAttributeInfo.TryGet(target)?.Export == false)
                {
                    if (reported.Add(target))
                    {
                        unimportable.Add(new UnimportableReference(type, target, targetPath));
                    }

                    continue;
                }

                var specifier = Specifier(sourcePath, targetPath);
                if (!namesBySpecifier.TryGetValue(specifier, out var names))
                {
                    names = new SortedSet<string>(StringComparer.Ordinal);
                    namesBySpecifier.Add(specifier, names);
                }

                names.Add(TypeScriptNames.For(target));
            }
        }

        var lines = namesBySpecifier
            .Select(pair => "import type { " + string.Join(", ", pair.Value) + " } from \"" + pair.Key + "\";")
            .ToList();

        return new Result(lines, unimportable);
    }

    /// <summary>
    /// Adds the user types the emitter writes for <paramref name="type"/>, in the order the emitter visits them. Duplicates are possible.
    /// </summary>
    private void CollectReferences(INamedTypeSymbol type, List<INamedTypeSymbol> referenced)
    {
        if (type.TypeKind == TypeKind.Enum)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (type.TypeKind == TypeKind.Interface)
        {
            CollectInterfaceReferences(type, new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default), seen, referenced);
            return;
        }

        // Mirrors TypeScriptEmitter.EmitInterface: an exported base becomes extends, any other base is inlined.
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType)
            {
                break;
            }

            if (!ReferenceEquals(current, type) && ExportAttributeInfo.TryGet(current) is not null)
            {
                referenced.Add(current);
                break;
            }

            CollectMemberReferences(current, seen, referenced);
        }
    }

    /// <summary>Mirrors the interface branch of <see cref="TypeScriptEmitter"/>: exported bases are extended, others are visited once.</summary>
    private void CollectInterfaceReferences(
        INamedTypeSymbol current,
        HashSet<INamedTypeSymbol> visited,
        HashSet<string> seen,
        List<INamedTypeSymbol> referenced)
    {
        if (!visited.Add(current))
        {
            return;
        }

        CollectMemberReferences(current, seen, referenced);

        foreach (var baseInterface in current.Interfaces)
        {
            if (ExportAttributeInfo.TryGet(baseInterface) is not null)
            {
                referenced.Add(baseInterface);
            }
            else
            {
                CollectInterfaceReferences(baseInterface, visited, seen, referenced);
            }
        }
    }

    private void CollectMemberReferences(INamedTypeSymbol owner, HashSet<string> seen, List<INamedTypeSymbol> referenced)
    {
        foreach (var member in owner.GetMembers())
        {
            if (!TransitiveExportCollector.IsExportableMember(member, out _) || !seen.Add(member.Name))
            {
                continue;
            }

            var memberType = member is IPropertySymbol property ? property.Type : ((IFieldSymbol)member).Type;
            referenced.AddRange(ReferencedFrom(memberType));
        }
    }

    /// <summary>
    /// The user types written by name for a member type. A plain user type counts itself and its type arguments;
    /// arrays, tuples and <c>Nullable&lt;T&gt;</c> are looked through, as in <see cref="ITypeMapper.GetReferencedUserTypes"/>.
    /// </summary>
    private IEnumerable<INamedTypeSymbol> ReferencedFrom(ITypeSymbol type)
    {
        var found = new List<INamedTypeSymbol>();

        if (type is INamedTypeSymbol { IsTupleType: false } named
            && named.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T
            && _mapper.RequiresExport(named))
        {
            found.Add(named);
        }

        found.AddRange(_mapper.GetReferencedUserTypes(type).OfType<INamedTypeSymbol>());
        return found;
    }

    /// <summary>
    /// Relative module specifier from the importing file to the target file: relative to the importing file's directory,
    /// using <c>/</c>, prefixed with <c>./</c> or <c>../</c>, and without the <c>.ts</c> extension.
    /// </summary>
    private static string Specifier(string sourcePath, string targetPath)
    {
        var sourceSegments = sourcePath.Split('/');
        var sourceDirectory = sourceSegments.Take(sourceSegments.Length - 1).ToArray();

        var target = targetPath.EndsWith(".ts", StringComparison.Ordinal)
            ? targetPath.Substring(0, targetPath.Length - ".ts".Length)
            : targetPath;
        var targetSegments = target.Split('/');

        var common = 0;
        while (common < sourceDirectory.Length
            && common < targetSegments.Length - 1
            && sourceDirectory[common] == targetSegments[common])
        {
            common++;
        }

        var parts = new List<string>();
        for (var index = common; index < sourceDirectory.Length; index++)
        {
            parts.Add("..");
        }

        for (var index = common; index < targetSegments.Length; index++)
        {
            parts.Add(targetSegments[index]);
        }

        var specifier = string.Join("/", parts);
        return specifier.StartsWith("../", StringComparison.Ordinal) ? specifier : "./" + specifier;
    }

    /// <summary>Result of <see cref="Resolve"/>.</summary>
    /// <param name="Lines">Import statements, one per source file, without trailing newlines.</param>
    /// <param name="Unimportable">References that cannot be imported because the target is declared with <c>Export = false</c>.</param>
    public sealed record Result(IReadOnlyList<string> Lines, IReadOnlyList<UnimportableReference> Unimportable);

    /// <summary>A reference from <paramref name="Referrer"/> to a non-exported <paramref name="Referenced"/> type in another file.</summary>
    /// <param name="Referrer">Type whose declaration names the referenced type.</param>
    /// <param name="Referenced">The referenced type declared with <c>Export = false</c>.</param>
    /// <param name="TargetPath">Output path of the file that declares <paramref name="Referenced"/>.</param>
    public sealed record UnimportableReference(INamedTypeSymbol Referrer, INamedTypeSymbol Referenced, string TargetPath);
}
