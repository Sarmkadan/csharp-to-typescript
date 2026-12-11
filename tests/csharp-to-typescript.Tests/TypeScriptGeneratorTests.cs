using System.Collections.Generic;
using System.Linq;
using CSharpToTypeScript.Emit;
using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Tests;

/// <summary>
/// End-to-end tests: each one runs the real generator over a consumer-style compilation and asserts on the emitted TypeScript.
/// </summary>
public class TypeScriptGeneratorTests
{
    private const string ReadmeSource = """
        using System;
        using System.Collections.Generic;
        using CSharpToTypeScript;

        [TypeScriptExport]
        public record OrderDto(Guid Id, string Customer, OrderStatus Status, List<LineDto> Lines, DateTime? ShippedAt);

        [TypeScriptExport]
        public record LineDto(string Sku, int Quantity, decimal Price);

        [TypeScriptExport]
        public enum OrderStatus { Pending, Paid, Shipped }
        """;

    private const string DefaultOutputPath = "Generated/types.ts";

    [Fact]
    public void Run_ReadmeSample_ProducesDocumentedTypesTs()
    {
        var run = GeneratorTestHost.Run(ReadmeSource);

        // The README block lists declarations as LineDto, OrderStatus, OrderDto. The emitter writes enums before
        // interfaces, each sorted by name, so the expected text follows the emitter order.
        Assert.Equal(DefaultOutputPath, run.Outputs.Single().Path);
        Assert.Equal(ReadmeTypesTs(), run.Content);
    }

    [Fact]
    public void Run_OnlyRootAnnotated_EmitsReferencedLineDtoAndOrderStatus()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record OrderDto(Guid Id, string Customer, OrderStatus Status, List<LineDto> Lines, DateTime? ShippedAt);

            public record LineDto(string Sku, int Quantity, decimal Price);

            public enum OrderStatus { Pending, Paid, Shipped }
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Single(run.Outputs);
        Assert.Equal(ReadmeTypesTs(), run.Content);
    }

    [Fact]
    public void Run_ExplicitOutputFile_ProducesSecondSourceWithDistinctPath()
    {
        const string source = """
            using System;
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record OrderDto(Guid Id, string Customer);

            [TypeScriptExport(OutputFile = "other.ts")]
            public record Ping(string Message);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Equal(2, run.Outputs.Count);
        Assert.Equal(2, run.Outputs.Select(output => output.Path).Distinct().Count());
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export interface OrderDto {",
                "  id: string;",
                "  customer: string;",
                "}"),
            run.Output(DefaultOutputPath).Content);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export interface Ping {",
                "  message: string;",
                "}"),
            run.Output("other.ts").Content);
    }

    [Fact]
    public void Run_AttributeOutputFileInDifferentSpellings_MergesIntoOneOutput()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport(OutputFile = @"admin\types.ts")]
            public record AdminDto(string Name);

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record AuditDto(string Actor);

            [TypeScriptExport(OutputFile = "./admin/types.ts")]
            public record RoleDto(string Role);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        var output = Assert.Single(run.Outputs);
        Assert.Equal("admin/types.ts", output.Path);
        Assert.Contains("export interface AdminDto {", output.Content);
        Assert.Contains("export interface AuditDto {", output.Content);
        Assert.Contains("export interface RoleDto {", output.Content);
    }

    [Fact]
    public void Run_AttributeOutputFileEqualToDefaultInOtherSpelling_JoinsDefaultOutput()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record OrderDto(string Customer);

            [TypeScriptExport(OutputFile = @"./Generated\types.ts")]
            public record LineDto(string Sku);
            """;

        var run = GeneratorTestHost.Run(source);

        var output = Assert.Single(run.Outputs);
        Assert.Equal(DefaultOutputPath, output.Path);
        Assert.Contains("export interface OrderDto {", output.Content);
        Assert.Contains("export interface LineDto {", output.Content);
    }

    [Fact]
    public void Run_EnumStyleNumericEnum_EmitsNumericEnum()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public enum OrderStatus { Pending, Paid, Shipped }

            [TypeScriptExport]
            public record OrderDto(OrderStatus Status);
            """;

        var defaultRun = GeneratorTestHost.Run(source);
        var numericRun = GeneratorTestHost.Run(source, new Dictionary<string, string>
        {
            ["CSharpToTypeScript_EnumStyle"] = "NumericEnum",
        });

        Assert.Contains("export type OrderStatus = \"Pending\" | \"Paid\" | \"Shipped\";", defaultRun.Content);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export enum OrderStatus {",
                "  Pending = 0,",
                "  Paid = 1,",
                "  Shipped = 2,",
                "}",
                "",
                "export interface OrderDto {",
                "  status: OrderStatus;",
                "}"),
            numericRun.Content);
    }

    [Fact]
    public void Run_NumericEnumUlongBacked_WritesOutputWithoutWriteFailure()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public enum Big : ulong { Zero = 0, Top = ulong.MaxValue }

            [TypeScriptExport]
            public record BigDto(Big Value);
            """;

        var run = GeneratorTestHost.Run(source, new Dictionary<string, string>
        {
            ["CSharpToTypeScript_EnumStyle"] = "NumericEnum",
        });

        Assert.DoesNotContain(
            run.RunResult.Diagnostics,
            diagnostic => diagnostic.Id == TypeScriptGenerator.OutputWriteFailedDiagnosticId);
        Assert.Contains("  Top = 18446744073709551615,", run.Content);
    }

    [Fact]
    public void Run_NamingPolicySnakeCase_RenamesMembers()
    {
        var run = GeneratorTestHost.Run(ReadmeSource, new Dictionary<string, string>
        {
            ["CSharpToTypeScript_NamingPolicy"] = "SnakeCase",
        });

        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export type OrderStatus = \"Pending\" | \"Paid\" | \"Shipped\";",
                "",
                "export interface LineDto {",
                "  sku: string;",
                "  quantity: number;",
                "  price: number;",
                "}",
                "",
                "export interface OrderDto {",
                "  id: string;",
                "  customer: string;",
                "  status: OrderStatus;",
                "  lines: LineDto[];",
                "  shipped_at: string | null;",
                "}"),
            run.Content);
    }

    [Fact]
    public void Run_ReadmeSample_CompilationHasNoErrors()
    {
        var run = GeneratorTestHost.Run(ReadmeSource);

        // Generator diagnostics are included so a CSTS error reported by the generator also fails this test.
        var errors = run.Compilation.GetDiagnostics()
            .Concat(run.RunResult.Results.SelectMany(result => result.Diagnostics))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

        Assert.Empty(errors);
    }

    [Fact]
    public void Run_SameCompilationTwice_ProducesIdenticalOutput()
    {
        var compilation = TestCompilation.Create(ReadmeSource);

        var first = GeneratorTestHost.Run(compilation);
        var second = GeneratorTestHost.Run(compilation);

        Assert.Equal(first.Outputs, second.Outputs);
        Assert.Equal(
            first.RunResult.GeneratedTrees.Select(tree => tree.ToString()),
            second.RunResult.GeneratedTrees.Select(tree => tree.ToString()));
    }

    [Fact]
    public void Run_RenamedTypes_DeclarationsAndReferencesUseExportName()
    {
        const string source = """
            using System.Collections.Generic;
            using CSharpToTypeScript;

            [TypeScriptExport(Name = "Order")]
            public record OrderDto(string Customer);

            [TypeScriptExport(Name = "Status")]
            public enum OrderStatus { Pending, Paid }

            [TypeScriptExport]
            public record Basket(
                OrderDto Main,
                List<OrderDto> Items,
                Dictionary<string, OrderDto> ByKey,
                OrderStatus State,
                OrderStatus? Previous,
                (OrderDto, int) Pair);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export type Status = \"Pending\" | \"Paid\";",
                "",
                "export interface Basket {",
                "  main: Order;",
                "  items: Order[];",
                "  byKey: Record<string, Order>;",
                "  state: Status;",
                "  previous: Status | null;",
                "  pair: [Order, number];",
                "}",
                "",
                "export interface Order {",
                "  customer: string;",
                "}"),
            run.Content);
    }

    [Fact]
    public void Run_AdminFileReferencesDefaultFile_EmitsRelativeImport()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record LineDto(string Sku);

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record AdminOrderDto(LineDto Line);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "import type { LineDto } from \"../Generated/types\";",
                "",
                "export interface AdminOrderDto {",
                "  line: LineDto;",
                "}"),
            run.Output("admin/types.ts").Content);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export interface LineDto {",
                "  sku: string;",
                "}"),
            run.Output(DefaultOutputPath).Content);
    }

    [Fact]
    public void Run_DefaultFileReferencesNestedFile_EmitsDotSlashImport()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record OrderDto(AuditDto Audit);

            [TypeScriptExport(OutputFile = "Generated/audit/types.ts")]
            public record AuditDto(string Actor);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "import type { AuditDto } from \"./audit/types\";",
                "",
                "export interface OrderDto {",
                "  audit: AuditDto;",
                "}"),
            run.Output(DefaultOutputPath).Content);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export interface AuditDto {",
                "  actor: string;",
                "}"),
            run.Output("Generated/audit/types.ts").Content);
    }

    [Fact]
    public void Run_TwoFilesReferenceEachOther_EmitsImportInBothDirections()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport(OutputFile = "a/types.ts")]
            public record ADto(BDto Peer);

            [TypeScriptExport(OutputFile = "b/types.ts")]
            public record BDto(ADto Owner);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "import type { BDto } from \"../b/types\";",
                "",
                "export interface ADto {",
                "  peer: BDto;",
                "}"),
            run.Output("a/types.ts").Content);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "import type { ADto } from \"../a/types\";",
                "",
                "export interface BDto {",
                "  owner: ADto;",
                "}"),
            run.Output("b/types.ts").Content);
    }

    [Fact]
    public void Run_RenamedTypeInOtherFile_ImportsExportName()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record AdminDto(OrderDto Order);

            [TypeScriptExport(Name = "Order")]
            public record OrderDto(string Customer);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "import type { Order } from \"../Generated/types\";",
                "",
                "export interface AdminDto {",
                "  order: Order;",
                "}"),
            run.Output("admin/types.ts").Content);
    }

    [Fact]
    public void Run_AllTypesInOneFile_EmitsNoImportLine()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record OrderDto(LineDto Line, Status State);

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record LineDto(string Sku);

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public enum Status { Pending, Paid }
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export type Status = \"Pending\" | \"Paid\";",
                "",
                "export interface LineDto {",
                "  sku: string;",
                "}",
                "",
                "export interface OrderDto {",
                "  line: LineDto;",
                "  state: Status;",
                "}"),
            run.Output("admin/types.ts").Content);
        Assert.Single(run.Outputs);
    }

    [Fact]
    public void Run_CrossFileImports_SortedBySpecifierWithNamesDeduplicated()
    {
        const string source = """
            using System.Collections.Generic;
            using CSharpToTypeScript;

            [TypeScriptExport(OutputFile = "zeta/types.ts")]
            public record ZetaDto(string X);

            [TypeScriptExport(OutputFile = "alpha/types.ts")]
            public record AlphaDto(string X);

            [TypeScriptExport]
            public record BetaDto(string X);

            [TypeScriptExport]
            public record GammaDto(string X);

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record AdminDto(
                ZetaDto Zeta,
                BetaDto Beta,
                AlphaDto Alpha,
                ZetaDto ZetaAgain,
                GammaDto Gamma,
                List<AlphaDto> Alphas);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "import type { BetaDto, GammaDto } from \"../Generated/types\";",
                "import type { AlphaDto } from \"../alpha/types\";",
                "import type { ZetaDto } from \"../zeta/types\";",
                "",
                "export interface AdminDto {",
                "  zeta: ZetaDto;",
                "  beta: BetaDto;",
                "  alpha: AlphaDto;",
                "  zetaAgain: ZetaDto;",
                "  gamma: GammaDto;",
                "  alphas: AlphaDto[];",
                "}"),
            run.Output("admin/types.ts").Content);
    }

    [Fact]
    public void Run_ReferenceToNonExportedTypeInOtherFile_ReportsCsts001AndOmitsImport()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport(Export = false)]
            public record HiddenDto(string Secret);

            [TypeScriptExport(OutputFile = "admin/types.ts")]
            public record AdminDto(HiddenDto Hidden);
            """;

        var run = GeneratorTestHost.Run(source);

        var diagnostic = Assert.Single(run.RunResult.Diagnostics, d => d.Id == TypeScriptGenerator.UnsupportedTypeDiagnosticId);
        Assert.Contains("AdminDto", diagnostic.GetMessage());
        Assert.Contains("HiddenDto", diagnostic.GetMessage());
        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export interface AdminDto {",
                "  hidden: HiddenDto;",
                "}"),
            run.Output("admin/types.ts").Content);
    }

    /// <summary>
    /// The README "Quick start" types.ts: enums first, then interfaces sorted by name, behind the emitter header.
    /// </summary>
    private static string ReadmeTypesTs() =>
        TypeScriptEmitter.Header + Lines(
            "",
            "export type OrderStatus = \"Pending\" | \"Paid\" | \"Shipped\";",
            "",
            "export interface LineDto {",
            "  sku: string;",
            "  quantity: number;",
            "  price: number;",
            "}",
            "",
            "export interface OrderDto {",
            "  id: string;",
            "  customer: string;",
            "  status: OrderStatus;",
            "  lines: LineDto[];",
            "  shippedAt: string | null;",
            "}");

    /// <summary>Joins lines with <c>\n</c> and newline-terminates each one.</summary>
    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + "\n"));
}
