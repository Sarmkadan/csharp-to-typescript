using System;
using System.Collections.Generic;
using System.Linq;
using CSharpToTypeScript.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpToTypeScript.Tests;

public class TransitiveExportCollectorTests
{
    [Fact]
    public void Collect_SelfReferencingType_TerminatesAndListsTypeOnce()
    {
        var compilation = TestCompilation.Create("""
            using System.Collections.Generic;

            class Node
            {
                public Node? Parent { get; set; }
                public List<Node> Children { get; set; } = new();
            }
            """);

        var result = Collect(compilation, "Node");

        Assert.Equal(new[] { "Node" }, Names(result));
    }

    [Fact]
    public void Collect_MutuallyRecursiveTypes_Terminate()
    {
        var compilation = TestCompilation.Create("""
            class A
            {
                public B? B { get; set; }
            }

            class B
            {
                public A? A { get; set; }
            }
            """);

        var result = Collect(compilation, "A");

        Assert.Equal(new[] { "A", "B" }, Names(result));
    }

    [Fact]
    public void Collect_RootsComeFirstInInputOrder_ThenDiscoveredTypesBreadthFirst()
    {
        var compilation = TestCompilation.Create("""
            class R1
            {
                public X? X { get; set; }
            }

            class R2
            {
                public Y? Y { get; set; }
            }

            class X
            {
                public Z? Z { get; set; }
            }

            class Y { }

            class Z { }
            """);

        var result = Collect(compilation, "R2", "R1");

        Assert.Equal(new[] { "R2", "R1", "Y", "X", "Z" }, Names(result));
    }

    [Fact]
    public void Collect_TypeReachableFromTwoRoots_IsListedOnce()
    {
        var compilation = TestCompilation.Create("""
            class R1
            {
                public Shared? S { get; set; }
            }

            class R2
            {
                public Shared? S { get; set; }
            }

            class Shared { }
            """);

        var result = Collect(compilation, "R1", "R2");

        Assert.Equal(new[] { "R1", "R2", "Shared" }, Names(result));
    }

    [Fact]
    public void Collect_TypesThroughArraysListsDictionariesTuplesAndNullable_AreDiscovered()
    {
        var compilation = TestCompilation.Create("""
            using System.Collections.Generic;

            class Holder
            {
                public Item[] Arr { get; set; } = new Item[0];
                public List<Item> Items { get; set; } = new();
                public Dictionary<string, Val> Map { get; set; } = new();
                public (Tup, int) Pair { get; set; }
                public Strct? Maybe { get; set; }
            }

            class Item { }
            class Val { }
            class Tup { }
            struct Strct { }
            """);

        var result = Collect(compilation, "Holder");

        Assert.Equal(new[] { "Holder", "Item", "Val", "Tup", "Strct" }, Names(result));
    }

    [Fact]
    public void Collect_IgnoredStaticPrivateConstAndIndexerMembers_AreNotCollected()
    {
        var compilation = TestCompilation.Create("""
            using CSharpToTypeScript;

            enum Konst { X }
            class Ignored { }
            class StaticType { }
            class Priv { }
            class Idx { }

            class Holder
            {
                [TypeScriptIgnore]
                public Ignored? IgnoredProp { get; set; }

                public static StaticType? Shared { get; set; }

                private Priv? Hidden { get; set; }

                public const Konst Constant = Konst.X;

                public Idx this[int index] => throw new System.NotImplementedException();
            }
            """);

        var result = Collect(compilation, "Holder");

        Assert.Equal(new[] { "Holder" }, Names(result));
    }

    [Fact]
    public void Collect_NonExportedBaseClass_IsCollectedWithItsMemberTypes()
    {
        var compilation = TestCompilation.Create("""
            class Derived : Base
            {
                public Own? Own { get; set; }
            }

            class Base
            {
                public BaseDto? Dto { get; set; }
            }

            class BaseDto { }
            class Own { }
            """);

        var result = Collect(compilation, "Derived");

        Assert.Equal(new[] { "Derived", "Own", "Base", "BaseDto" }, Names(result));
    }

    [Fact]
    public void Collect_FrameworkTypes_AreNeverCollected()
    {
        var compilation = TestCompilation.Create("""
            using System;
            using System.Collections.Generic;

            class Holder
            {
                public Guid Id { get; set; }
                public DateTime Created { get; set; }
                public List<int> Numbers { get; set; } = new();
            }
            """);

        var result = Collect(compilation, "Holder");

        Assert.Equal(new[] { "Holder" }, Names(result));
    }

    [Fact]
    public void Collect_OpenGenericRoot_IsExcludedAndReportedUnsupported_ConstructedPropertyIsAdmitted()
    {
        var compilation = TestCompilation.Create("""
            class Box<T>
            {
                public T? Value { get; set; }
            }

            class Holder
            {
                public Box<int>? Inner { get; set; }
            }
            """);

        var collector = new TransitiveExportCollector(new DefaultTypeMapper(new GeneratorOptions()));
        var result = collector.Collect(new[] { Type(compilation, "Box`1"), Type(compilation, "Holder") });

        Assert.Equal(new[] { "Holder", "Box" }, Names(result));
        Assert.Equal(1, result[1].Arity);
        Assert.False(result[1].IsDefinition);
        Assert.Equal(new[] { "Box" }, Names(collector.Unsupported));
    }

    [Fact]
    public void Collect_CalledTwiceOnSameInstance_ResetsUnsupported()
    {
        var compilation = TestCompilation.Create("""
            class Box<T> { }

            class Holder { }
            """);

        var collector = new TransitiveExportCollector(new DefaultTypeMapper(new GeneratorOptions()));

        collector.Collect(new[] { Type(compilation, "Box`1") });
        Assert.Equal(new[] { "Box" }, Names(collector.Unsupported));

        var result = collector.Collect(new[] { Type(compilation, "Holder") });

        Assert.Equal(new[] { "Holder" }, Names(result));
        Assert.Empty(collector.Unsupported);
    }

    [Fact]
    public void Constructor_NullMapper_ThrowsArgumentNullException()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new TransitiveExportCollector(null!));

        Assert.Equal("mapper", exception.ParamName);
    }

    private static IReadOnlyList<INamedTypeSymbol> Collect(CSharpCompilation compilation, params string[] rootNames)
    {
        var collector = new TransitiveExportCollector(new DefaultTypeMapper(new GeneratorOptions()));
        return collector.Collect(rootNames.Select(name => Type(compilation, name)).ToArray());
    }

    private static INamedTypeSymbol Type(CSharpCompilation compilation, string metadataName) =>
        compilation.GetTypeByMetadataName(metadataName)
        ?? throw new InvalidOperationException($"Type '{metadataName}' was not found in the compilation.");

    private static string[] Names(IEnumerable<INamedTypeSymbol> types) => types.Select(type => type.Name).ToArray();
}
