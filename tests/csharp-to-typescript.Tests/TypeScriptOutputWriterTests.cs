using System;
using System.IO;
using System.Text;
using CSharpToTypeScript.Emit;

namespace CSharpToTypeScript.Tests;

public sealed class TypeScriptOutputWriterTests : IDisposable
{
    private static readonly DateTime FixedPastWriteTimeUtc = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _root;

    public TypeScriptOutputWriterTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "csts-writer-tests-" + Guid.NewGuid().ToString("N"));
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
    public void TryWrite_NewFile_WritesFileAndReturnsNormalisedFullPath()
    {
        var projectDir = CreateProjectDir();

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, "out/types.ts", "export type A = string;\n", out var fullPath, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(Path.GetFullPath(Path.Combine(projectDir, "out", "types.ts")), fullPath);
        Assert.Equal("export type A = string;\n", File.ReadAllText(fullPath));
    }

    [Fact]
    public void TryWrite_MissingNestedParents_CreatesDirectories()
    {
        var projectDir = CreateProjectDir();

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, Path.Combine("a", "b", "c", "types.ts"), "x\n", out var fullPath, out _);

        Assert.True(ok);
        Assert.True(File.Exists(Path.Combine(projectDir, "a", "b", "c", "types.ts")));
        Assert.Equal(Path.GetFullPath(Path.Combine(projectDir, "a", "b", "c", "types.ts")), fullPath);
    }

    [Fact]
    public void TryWrite_NonAsciiContent_IsWrittenAsUtf8WithoutBom()
    {
        var projectDir = CreateProjectDir();
        const string content = "// Café 日本語 ✓\nexport type Name = \"Zoë\";\n";

        TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", content, out var fullPath, out _);

        var bytes = File.ReadAllBytes(fullPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal(content, Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void TryWrite_CrLfInContent_IsWrittenAsLf()
    {
        var projectDir = CreateProjectDir();

        TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "line1\r\nline2\r\n", out var fullPath, out _);

        Assert.Equal("line1\nline2\n", File.ReadAllText(fullPath));
        Assert.DoesNotContain((byte)'\r', File.ReadAllBytes(fullPath));
    }

    [Fact]
    public void TryWrite_IdenticalContent_DoesNotRewriteFile()
    {
        var projectDir = CreateProjectDir();
        TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "export {};\n", out var fullPath, out _);
        File.SetLastWriteTimeUtc(fullPath, FixedPastWriteTimeUtc);

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "export {};\n", out _, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(FixedPastWriteTimeUtc, File.GetLastWriteTimeUtc(fullPath));
    }

    [Fact]
    public void TryWrite_DifferentContent_RewritesFile()
    {
        var projectDir = CreateProjectDir();
        TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "export {};\n", out var fullPath, out _);
        File.SetLastWriteTimeUtc(fullPath, FixedPastWriteTimeUtc);

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "export type X = 1;\n", out _, out _);

        Assert.True(ok);
        Assert.Equal("export type X = 1;\n", File.ReadAllText(fullPath));
        Assert.NotEqual(FixedPastWriteTimeUtc, File.GetLastWriteTimeUtc(fullPath));
    }

    [Fact]
    public void TryWrite_ExistingCrLfFileWithSameLines_IsRewrittenAsLf()
    {
        var projectDir = CreateProjectDir();
        var fullPath = Path.Combine(projectDir, "types.ts");
        File.WriteAllBytes(fullPath, Encoding.UTF8.GetBytes("export {};\r\n"));

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "export {};\n", out _, out _);

        Assert.True(ok);
        Assert.Equal("export {};\n", Encoding.UTF8.GetString(File.ReadAllBytes(fullPath)));
    }

    [Fact]
    public void TryWrite_RelativePathWithParentSegment_ResolvesOutsideProjectDir()
    {
        var projectDir = CreateProjectDir();
        var expected = Path.GetFullPath(Path.Combine(_root, "frontend", "src", "api", "types.ts"));

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, Path.Combine("..", "frontend", "src", "api", "types.ts"), "export {};\n", out var fullPath, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(expected, fullPath);
        Assert.True(File.Exists(expected));
        Assert.False(File.Exists(Path.Combine(projectDir, "frontend", "src", "api", "types.ts")));
    }

    [Fact]
    public void TryWrite_TargetIsExistingDirectory_ReturnsFalseWithError()
    {
        var projectDir = CreateProjectDir();
        Directory.CreateDirectory(Path.Combine(projectDir, "types.ts"));

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, "types.ts", "export {};\n", out _, out var error);

        Assert.False(ok);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void TryWrite_ParentSegmentIsRegularFile_ReturnsFalseWithError()
    {
        var projectDir = CreateProjectDir();
        File.WriteAllText(Path.Combine(projectDir, "blocker"), "not a directory");

        var ok = TypeScriptOutputWriter.TryWrite(projectDir, Path.Combine("blocker", "types.ts"), "export {};\n", out _, out var error);

        Assert.False(ok);
        Assert.False(string.IsNullOrEmpty(error));
    }

    private string CreateProjectDir()
    {
        var projectDir = Path.Combine(_root, "project");
        Directory.CreateDirectory(projectDir);
        return projectDir;
    }
}
