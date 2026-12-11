using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpToTypeScript.Tests;

/// <summary>
/// Builds in-memory compilations for tests that need real Roslyn symbols.
/// </summary>
internal static class TestCompilation
{
    /// <summary>
    /// Creates a nullable-enabled compilation of <paramref name="source"/> that references the BCL, System.Text.Json and the generator assembly.
    /// </summary>
    /// <param name="source">C# source text of the compilation unit.</param>
    /// <param name="allowUnsafe">Enables unsafe code, needed for pointer and function pointer members.</param>
    public static CSharpCompilation Create(string source, bool allowUnsafe = false)
    {
        var references = BclReferences()
            .Append(MetadataReference.CreateFromFile(typeof(TypeScriptExportAttribute).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute).Assembly.Location))
            .ToArray();

        return CreateWith(source, references, allowUnsafe);
    }

    /// <summary>
    /// Creates the same kind of compilation as <see cref="Create"/> but without a reference to the generator assembly,
    /// so attribute symbols can only come from source the generator adds (as in a real consumer project).
    /// </summary>
    /// <param name="source">C# source text of the compilation unit.</param>
    public static CSharpCompilation CreateWithoutGeneratorReference(string source) =>
        CreateWith(source, BclReferences().ToArray(), allowUnsafe: false);

    private static CSharpCompilation CreateWith(string source, MetadataReference[] references, bool allowUnsafe) =>
        CSharpCompilation.Create(
            "TestAssembly",
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: allowUnsafe,
                nullableContextOptions: NullableContextOptions.Enable));

    private static IEnumerable<MetadataReference> BclReferences()
    {
        yield return MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        yield return MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location);
        yield return MetadataReference.CreateFromFile(Assembly.Load("System.Collections").Location);
        yield return MetadataReference.CreateFromFile(Assembly.Load("System.Linq").Location);
        yield return MetadataReference.CreateFromFile(Assembly.Load("System.Collections.Immutable").Location);
        // Uri is implemented in System.Private.Uri; without this reference it resolves to an error type.
        yield return MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location);
        // The generator assembly targets netstandard2.0, so its attribute base type is forwarded through netstandard.
        yield return MetadataReference.CreateFromFile(Assembly.Load("netstandard").Location);
    }

    /// <summary>
    /// Finds a public property declared directly on <paramref name="typeName"/>.
    /// </summary>
    /// <param name="compilation">The compilation that declares the type.</param>
    /// <param name="typeName">Metadata name of the containing type, e.g. <c>Probe</c>.</param>
    /// <param name="propertyName">Name of the property.</param>
    /// <exception cref="InvalidOperationException">The type or property does not exist.</exception>
    public static IPropertySymbol GetProperty(CSharpCompilation compilation, string typeName, string propertyName)
    {
        var type = compilation.GetTypeByMetadataName(typeName)
            ?? throw new InvalidOperationException($"Type '{typeName}' was not found in the compilation.");

        return type.GetMembers(propertyName).OfType<IPropertySymbol>().Single();
    }
}
