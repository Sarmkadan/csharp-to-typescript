using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CSharpToTypeScript.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpToTypeScript.Tests;

/// <summary>
/// Drives the generator through its output plumbing: string escaping in the generated constants, hint and class naming,
/// determinism across syntax tree order, and the optional write of the <c>.ts</c> file to <c>projectdir</c>.
/// </summary>
public sealed class TypeScriptGeneratorOutputTests : IDisposable
{
    private const string AttributesHintName = "CSharpToTypeScript.Attributes.g.cs";
    private const string DefaultOutputPath = "Generated/types.ts";

    // FNV-1a of "Generated/types.ts", computed once. Hint name and class name both derive from it.
    private const string DefaultPathHash = "e4d2d287";

    private readonly string _root;

    public TypeScriptGeneratorOutputTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "csts-generator-output-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Run_StringEnumWithQuotes_GeneratedConstantRoundTripsAndCompiles()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public enum OrderStatus { Pending, Paid }

            [TypeScriptExport]
            public record OrderDto(OrderStatus Status);
            """;

        var run = GeneratorTestHost.Run(source, new Dictionary<string, string>
        {
            ["CSharpToTypeScript_EnumStyle"] = "StringEnum",
        });

        var errors = run.Compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.Empty(errors);

        Assert.Equal(
            TypeScriptEmitter.Header + Lines(
                "",
                "export enum OrderStatus {",
                "  Pending = \"Pending\",",
                "  Paid = \"Paid\",",
                "}",
                "",
                "export interface OrderDto {",
                "  status: OrderStatus;",
                "}"),
            run.Content);
    }

    [Fact]
    public void Run_OutputPathsSanitiseToSameIdentifier_ProducesDistinctSourcesAndCompiles()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport(OutputFile = "a/b.ts")]
            public record Slash(int Value);

            [TypeScriptExport(OutputFile = "a_b.ts")]
            public record Underscore(int Value);
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Equal(2, run.Outputs.Count);
        Assert.Equal(new[] { "a/b.ts", "a_b.ts" }, run.Outputs.Select(output => output.Path).OrderBy(path => path, StringComparer.Ordinal));

        var trees = OutputTrees(run);
        Assert.Equal(2, trees.Count);
        Assert.Equal(2, trees.Select(HintNameOf).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, trees.Select(ClassNameOf).Distinct(StringComparer.Ordinal).Count());

        var errors = run.Compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.Empty(errors);
    }

    [Fact]
    public void Run_SameTypesInOppositeTreeOrder_ProducesIdenticalContent()
    {
        const string first = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record OrderDto(Status State, LineDto Line);
            """;

        const string second = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public enum Status { Open, Closed }

            [TypeScriptExport]
            public record LineDto(string Sku);
            """;

        var treeFirst = CSharpSyntaxTree.ParseText(first, path: "First.cs");
        var treeSecond = CSharpSyntaxTree.ParseText(second, path: "Second.cs");

        var forward = GeneratorTestHost.Run(CreateCompilation(treeFirst, treeSecond));
        var reversed = GeneratorTestHost.Run(CreateCompilation(treeSecond, treeFirst));

        Assert.Single(forward.Outputs);
        Assert.Single(reversed.Outputs);
        Assert.Equal(forward.Content, reversed.Content);
    }

    [Fact]
    public void Run_DefaultPath_HintAndClassNamesAreStableAcrossRuns()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record PingDto(int Id);
            """;

        var firstRun = GeneratorTestHost.Run(source);
        var secondRun = GeneratorTestHost.Run(source);

        var expectedHint = "Generated_types_ts_" + DefaultPathHash + ".g.cs";
        var expectedClass = "TypeScriptOutput_" + DefaultPathHash;

        foreach (var run in new[] { firstRun, secondRun })
        {
            Assert.Equal(DefaultOutputPath, run.Outputs.Single().Path);

            var tree = Assert.Single(OutputTrees(run));
            Assert.Equal(expectedHint, HintNameOf(tree));
            Assert.Equal(expectedClass, ClassNameOf(tree));
        }
    }

    [Fact]
    public void Run_NoExportedTypes_ProducesNoSourcesAndNoDiagnostics()
    {
        const string source = """
            namespace Consumer
            {
                public class Plain
                {
                    public int Value { get; set; }
                }
            }
            """;

        var run = GeneratorTestHost.Run(source);

        Assert.Empty(run.Outputs);
        Assert.Empty(OutputTrees(run));
        Assert.Empty(run.RunResult.Diagnostics);
    }

    [Fact]
    public void Run_ProjectDir_WritesDefaultAndOverrideFilesWithGeneratedContent()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record DefaultDto(int Id);

            [TypeScriptExport(OutputFile = "shared/custom.ts")]
            public record CustomDto(string Name);
            """;

        var projectDir = Path.Combine(_root, "project");
        Directory.CreateDirectory(projectDir);

        var run = GeneratorTestHost.Run(source, new Dictionary<string, string>
        {
            ["projectdir"] = projectDir,
        });

        Assert.Equal(2, run.Outputs.Count);

        var defaultFile = Path.Combine(projectDir, "Generated", "types.ts");
        var customFile = Path.Combine(projectDir, "shared", "custom.ts");

        Assert.True(File.Exists(defaultFile));
        Assert.True(File.Exists(customFile));
        Assert.Equal(run.Output(DefaultOutputPath).Content, File.ReadAllText(defaultFile));
        Assert.Equal(run.Output("shared/custom.ts").Content, File.ReadAllText(customFile));
    }

    [Fact]
    public void Run_ProjectDirAndWriteToDiskFalse_DoesNotWriteFileButStillAddsSource()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record PingDto(int Id);
            """;

        var projectDir = Path.Combine(_root, "project");
        Directory.CreateDirectory(projectDir);

        var run = GeneratorTestHost.Run(source, new Dictionary<string, string>
        {
            ["projectdir"] = projectDir,
            ["CSharpToTypeScript_WriteToDisk"] = "false",
        });

        Assert.Empty(run.RunResult.Diagnostics);
        Assert.Single(run.Outputs);
        Assert.Equal(DefaultOutputPath, run.Outputs.Single().Path);
        Assert.Contains("PingDto", run.Output(DefaultOutputPath).Content);
        Assert.False(File.Exists(Path.Combine(projectDir, "Generated", "types.ts")));
    }

    [Fact]
    public void Run_ProjectDirParentIsFile_ReportsCsts003AndStillAddsSource()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public record PingDto(int Id);
            """;

        var blocker = Path.Combine(_root, "blocker");
        File.WriteAllText(blocker, "not a directory");
        var projectDir = Path.Combine(blocker, "project");

        var run = GeneratorTestHost.Run(source, new Dictionary<string, string>
        {
            ["projectdir"] = projectDir,
        });

        var diagnostic = Assert.Single(
            run.RunResult.Diagnostics,
            candidate => candidate.Id == TypeScriptGenerator.OutputWriteFailedDiagnosticId);

        Assert.Contains(DefaultOutputPath, diagnostic.GetMessage());
        Assert.Single(run.Outputs);
        Assert.Equal(DefaultOutputPath, run.Outputs.Single().Path);
        Assert.Single(OutputTrees(run));
    }

    private CSharpCompilation CreateCompilation(params SyntaxTree[] trees)
    {
        var template = TestCompilation.Create(string.Empty);

        return CSharpCompilation.Create(
            "TestAssembly",
            trees,
            template.References,
            template.Options);
    }

    private static List<SyntaxTree> OutputTrees(GeneratorTestRun run) =>
        run.RunResult.GeneratedTrees
            .Where(tree => !tree.FilePath.EndsWith(AttributesHintName, StringComparison.Ordinal))
            .ToList();

    private static string HintNameOf(SyntaxTree tree) => Path.GetFileName(tree.FilePath);

    private static string ClassNameOf(SyntaxTree tree) =>
        tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single().Identifier.ValueText;

    /// <summary>Joins lines with <c>\n</c> and newline-terminates each one.</summary>
    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + "\n"));
}
