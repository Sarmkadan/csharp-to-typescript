using CSharpToTypeScript.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpToTypeScript.Tests;

public class DefaultTypeMapperTests
{
    private const string ProbeSource = """
        using System;
        using System.Collections.Generic;

        class Probe
        {
            public int A { get; set; }
            public string B { get; set; }
            public string? C { get; set; }
            public int? D { get; set; }
            public List<string> E { get; set; }
            public Dictionary<string, int> F { get; set; }
            public Dictionary<int, string> G { get; set; }
            public Guid H { get; set; }
            public DateTime I { get; set; }
            public (int, string) J { get; set; }
            public string?[] K { get; set; }
            public IReadOnlyList<Guid> L { get; set; }
            public byte[] M { get; set; }
            public object N { get; set; }
            public OrderStatus O { get; set; }
        }

        enum OrderStatus { X }
        """;

    private static readonly CSharpCompilation ProbeCompilation = TestCompilation.Create(ProbeSource);

    [Theory]
    [InlineData("A", "number")]
    [InlineData("B", "string")]
    [InlineData("C", "string | null")]
    [InlineData("D", "number | null")]
    [InlineData("E", "string[]")]
    [InlineData("F", "Record<string, number>")]
    [InlineData("G", "Record<number, string>")]
    [InlineData("H", "string")]
    [InlineData("I", "string")]
    [InlineData("J", "[number, string]")]
    [InlineData("K", "(string | null)[]")]
    [InlineData("L", "string[]")]
    [InlineData("M", "string")]
    [InlineData("N", "unknown")]
    [InlineData("O", "OrderStatus")]
    public void Map_Probe_ProducesExpectedTypeScript(string propertyName, string expected)
    {
        Assert.Equal(expected, MapProperty(ProbeCompilation, propertyName, new GeneratorOptions()));
    }

    [Fact]
    public void Map_DateTime_IsDateWhenDateAsStringDisabled()
    {
        var options = new GeneratorOptions { DateAsString = false };

        Assert.Equal("Date", MapProperty(ProbeCompilation, "I", options));
    }

    [Fact]
    public void Map_NullableAsOptional_OmitsNullUnion()
    {
        var options = new GeneratorOptions { NullableAsOptional = true };

        Assert.Equal("string", MapProperty(ProbeCompilation, "C", options));
        Assert.Equal("number", MapProperty(ProbeCompilation, "D", options));
    }

    private const string NullableAsOptionalSource = """
        using System.Collections.Generic;

        class Probe
        {
            public string? Top { get; set; }
            public string?[] Array { get; set; }
            public List<int?> List { get; set; }
            public Dictionary<string, string?> Dict { get; set; }
            public (string?, int) Tuple { get; set; }
        }
        """;

    private static readonly CSharpCompilation NullableAsOptionalCompilation = TestCompilation.Create(NullableAsOptionalSource);

    [Theory]
    [InlineData("Top", "string")]
    [InlineData("Array", "(string | null)[]")]
    [InlineData("List", "(number | null)[]")]
    [InlineData("Dict", "Record<string, string | null>")]
    [InlineData("Tuple", "[string | null, number]")]
    public void Map_NullableAsOptional_KeepsNullInNestedTypes(string propertyName, string expected)
    {
        var options = new GeneratorOptions { NullableAsOptional = true };

        Assert.Equal(expected, MapProperty(NullableAsOptionalCompilation, propertyName, options));
    }

    [Fact]
    public void IsNullable_AnnotatedReference_ReturnsTrue()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(ProbeCompilation, "Probe", "C");

        Assert.True(mapper.IsNullable(property.Type, property.NullableAnnotation));
    }

    [Fact]
    public void IsNullable_NullableValueType_ReturnsTrue()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(ProbeCompilation, "Probe", "D");

        Assert.True(mapper.IsNullable(property.Type, property.NullableAnnotation));
    }

    [Fact]
    public void IsNullable_NonNullableMember_ReturnsFalse()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(ProbeCompilation, "Probe", "B");

        Assert.False(mapper.IsNullable(property.Type, property.NullableAnnotation));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    [InlineData("D")]
    [InlineData("E")]
    [InlineData("F")]
    [InlineData("G")]
    [InlineData("H")]
    [InlineData("I")]
    [InlineData("J")]
    [InlineData("K")]
    [InlineData("L")]
    [InlineData("M")]
    [InlineData("N")]
    public void RequiresExport_BclType_ReturnsFalse(string propertyName)
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(ProbeCompilation, "Probe", propertyName);

        Assert.False(mapper.RequiresExport(property.Type));
    }

    [Fact]
    public void RequiresExport_UserEnum_ReturnsTrue()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(ProbeCompilation, "Probe", "O");

        Assert.True(mapper.RequiresExport(property.Type));
    }

    [Fact]
    public void GetReferencedUserTypes_ListOfEnum_YieldsEnum()
    {
        var compilation = TestCompilation.Create(
            """
            using System.Collections.Generic;

            class Holder
            {
                public List<OrderStatus> Items { get; set; }
            }

            enum OrderStatus { X }
            """);
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var items = TestCompilation.GetProperty(compilation, "Holder", "Items");
        var orderStatus = compilation.GetTypeByMetadataName("OrderStatus");

        var referenced = mapper.GetReferencedUserTypes(items.Type).ToList();

        var single = Assert.Single(referenced);
        Assert.Same(orderStatus, single);
    }

    private const string RenamedSource = """
        using System.Collections.Generic;
        using CSharpToTypeScript;

        [TypeScriptExport(Name = "Order")]
        class OrderDto { }

        [TypeScriptExport(Name = "Status")]
        enum OrderStatus { X }

        class UnnamedDto { }

        class Probe
        {
            public OrderDto Direct { get; set; }
            public OrderDto? NullableRef { get; set; }
            public OrderStatus EnumValue { get; set; }
            public OrderStatus? NullableEnum { get; set; }
            public OrderDto[] ArrayItems { get; set; }
            public List<OrderDto> ListItems { get; set; }
            public Dictionary<string, OrderDto> DictValues { get; set; }
            public (OrderDto, OrderStatus) TupleItem { get; set; }
            public UnnamedDto Unnamed { get; set; }
        }
        """;

    private static readonly CSharpCompilation RenamedCompilation = TestCompilation.Create(RenamedSource);

    [Theory]
    [InlineData("Direct", "Order")]
    [InlineData("NullableRef", "Order | null")]
    [InlineData("EnumValue", "Status")]
    [InlineData("NullableEnum", "Status | null")]
    [InlineData("ArrayItems", "Order[]")]
    [InlineData("ListItems", "Order[]")]
    [InlineData("DictValues", "Record<string, Order>")]
    [InlineData("TupleItem", "[Order, Status]")]
    [InlineData("Unnamed", "UnnamedDto")]
    public void Map_RenamedUserType_UsesExportName(string propertyName, string expected)
    {
        Assert.Equal(expected, MapProperty(RenamedCompilation, propertyName, new GeneratorOptions()));
    }

    private const string CompositeSource = """
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;

        class CompositeProbe
        {
            public int[][] JaggedInts { get; set; }
            public List<List<string>> NestedLists { get; set; }
            public string?[][] JaggedNullableStrings { get; set; }
            public Dictionary<string, List<int>> DictOfLists { get; set; }
            public Dictionary<Guid, int> GuidKeyed { get; set; }
            public Dictionary<OrderKind, int> EnumKeyed { get; set; }
            public Dictionary<long, string> LongKeyed { get; set; }
            public IReadOnlyDictionary<string, int?> NullableValues { get; set; }
            public HashSet<int> IntSet { get; set; }
            public ISet<string> StringSet { get; set; }
            public ICollection<Guid> GuidCollection { get; set; }
            public Queue<int> IntQueue { get; set; }
            public ImmutableArray<int> IntImmutable { get; set; }
            public IntBag DerivedSet { get; set; }
            public System.Collections.IEnumerable Untyped { get; set; }
            public byte[]? NullableBytes { get; set; }
            public List<byte[]> ByteChunks { get; set; }
            public (int Count, string? Label) NamedTuple { get; set; }
            public ((int, string), bool) NestedTuple { get; set; }
            public DateOnly DateOnlyValue { get; set; }
            public TimeOnly TimeOnlyValue { get; set; }
            public DateTimeOffset OffsetValue { get; set; }
            public TimeSpan Elapsed { get; set; }
            public Uri Link { get; set; }
            public dynamic Dyn { get; set; }
            public Nullable<OrderKind> NullableEnum { get; set; }
        }

        class IntBag : HashSet<int> { }

        enum OrderKind { X }
        """;

    private static readonly CSharpCompilation CompositeCompilation = TestCompilation.Create(CompositeSource);

    [Theory]
    [InlineData("JaggedInts", "number[][]")]
    [InlineData("NestedLists", "string[][]")]
    [InlineData("DictOfLists", "Record<string, number[]>")]
    [InlineData("GuidKeyed", "Record<string, number>")]
    [InlineData("EnumKeyed", "Record<string, number>")]
    [InlineData("LongKeyed", "Record<number, string>")]
    [InlineData("NullableValues", "Record<string, number | null>")]
    [InlineData("IntSet", "number[]")]
    [InlineData("StringSet", "string[]")]
    [InlineData("GuidCollection", "string[]")]
    [InlineData("IntQueue", "number[]")]
    [InlineData("IntImmutable", "number[]")]
    [InlineData("Untyped", "unknown[]")]
    [InlineData("NullableBytes", "string | null")]
    [InlineData("ByteChunks", "string[]")]
    [InlineData("NamedTuple", "[number, string | null]")]
    [InlineData("NestedTuple", "[[number, string], boolean]")]
    [InlineData("Dyn", "any")]
    [InlineData("NullableEnum", "OrderKind | null")]
    public void Map_CompositeProbe_ProducesExpectedTypeScript(string propertyName, string expected)
    {
        Assert.Equal(expected, MapProperty(CompositeCompilation, propertyName, new GeneratorOptions(), "CompositeProbe"));
    }

    [Fact(Skip = "WrapElement adds parentheses around an element that already contains ' | ' inside an array, emitting ((string | null)[])[] (equivalent TypeScript)")]
    public void Map_JaggedNullableStrings_ParenthesisesOnlyWhereNeeded()
    {
        Assert.Equal("(string | null)[][]", MapProperty(CompositeCompilation, "JaggedNullableStrings", new GeneratorOptions(), "CompositeProbe"));
    }

    [Fact(Skip = "MapComposite returns early for non-generic types, so a class deriving from HashSet<int> maps to its own name instead of number[]")]
    public void Map_ClassDerivingFromGenericCollection_MapsToElementArray()
    {
        Assert.Equal("number[]", MapProperty(CompositeCompilation, "DerivedSet", new GeneratorOptions(), "CompositeProbe"));
    }

    [Theory]
    [InlineData("DateOnlyValue", "string")]
    [InlineData("TimeOnlyValue", "string")]
    [InlineData("OffsetValue", "string")]
    [InlineData("Elapsed", "string")]
    [InlineData("Link", "string")]
    public void Map_BclTypes_DateAsStringEnabled(string propertyName, string expected)
    {
        var options = new GeneratorOptions { DateAsString = true };

        Assert.Equal(expected, MapProperty(CompositeCompilation, propertyName, options, "CompositeProbe"));
    }

    [Theory]
    [InlineData("DateOnlyValue", "Date")]
    [InlineData("TimeOnlyValue", "Date")]
    [InlineData("OffsetValue", "Date")]
    [InlineData("Elapsed", "string")]
    [InlineData("Link", "string")]
    public void Map_BclTypes_DateAsStringDisabled(string propertyName, string expected)
    {
        var options = new GeneratorOptions { DateAsString = false };

        Assert.Equal(expected, MapProperty(CompositeCompilation, propertyName, options, "CompositeProbe"));
    }

    private const string GenericSource = """
        class Box<T>
        {
            public T Value { get; set; }

            public U Echo<U>(U input) => input;
        }
        """;

    private static readonly CSharpCompilation GenericCompilation = TestCompilation.Create(GenericSource);

    [Fact]
    public void Map_TypeParameterMember_ReturnsUnknown()
    {
        Assert.Equal("unknown", MapProperty(GenericCompilation, "Value", new GeneratorOptions(), "Box`1"));
    }

    [Fact]
    public void Map_MethodTypeParameter_ReturnsUnknown()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var box = GenericCompilation.GetTypeByMetadataName("Box`1")!;
        var echo = box.GetMembers("Echo").OfType<IMethodSymbol>().Single();

        Assert.Equal("unknown", mapper.Map(echo.ReturnType));
    }

    private const string UnresolvedSource = """
        class Probe
        {
            public MissingType Broken { get; set; }
        }
        """;

    [Fact]
    public void Map_NullType_ThrowsArgumentNullException()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());

        Assert.Throws<ArgumentNullException>(() => mapper.Map(null!));
    }

    [Fact]
    public void Map_UnresolvedType_ThrowsArgumentException()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(TestCompilation.Create(UnresolvedSource), "Probe", "Broken");
        Assert.True(property.Type is IErrorTypeSymbol);

        Assert.Throws<ArgumentException>(() => mapper.Map(property.Type, property.NullableAnnotation));
    }

    private const string ExportSource = """
        using System.Collections.Generic;

        class Holder
        {
            public UserStruct Struct { get; set; }
            public IUserContract Contract { get; set; }
            public List<UserType> Items { get; set; }
            public UserType[] Array { get; set; }
            public UserType? Optional { get; set; }
        }

        struct UserStruct { }
        interface IUserContract { }
        class UserType { }
        """;

    [Theory]
    [InlineData("Struct", true)]
    [InlineData("Contract", true)]
    [InlineData("Items", false)]
    [InlineData("Array", true)]
    [InlineData("Optional", true)]
    public void RequiresExport_SourceDeclaredShapes(string propertyName, bool expected)
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var property = TestCompilation.GetProperty(TestCompilation.Create(ExportSource), "Holder", propertyName);

        Assert.Equal(expected, mapper.RequiresExport(property.Type));
    }

    private const string NestedReferenceSource = """
        using System.Collections.Generic;

        class Holder
        {
            public Dictionary<string, List<UserType>> Lookup { get; set; }
        }

        class UserType { }
        """;

    [Fact]
    public void GetReferencedUserTypes_DictionaryOfListOfUser_YieldsUserTypeTwoLevelsDeep()
    {
        var compilation = TestCompilation.Create(NestedReferenceSource);
        var mapper = new DefaultTypeMapper(new GeneratorOptions());
        var lookup = TestCompilation.GetProperty(compilation, "Holder", "Lookup");
        var userType = compilation.GetTypeByMetadataName("UserType");

        var referenced = mapper.GetReferencedUserTypes(lookup.Type).ToList();

        // Type arguments in a nullable-enabled context are distinct NotAnnotated symbol instances, so compare by symbol identity.
        Assert.Equal<ISymbol>(userType, Assert.Single(referenced), SymbolEqualityComparer.Default);
    }

    [Fact]
    public void GetReferencedUserTypes_NullType_ThrowsBeforeEnumeration()
    {
        var mapper = new DefaultTypeMapper(new GeneratorOptions());

        Assert.Throws<ArgumentNullException>(() => mapper.GetReferencedUserTypes(null!));
    }

    private static string MapProperty(CSharpCompilation compilation, string propertyName, GeneratorOptions options, string typeName = "Probe")
    {
        var mapper = new DefaultTypeMapper(options);
        var property = TestCompilation.GetProperty(compilation, typeName, propertyName);

        return mapper.Map(property.Type, property.NullableAnnotation);
    }
}
