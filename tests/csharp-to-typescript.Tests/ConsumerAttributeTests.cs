using System.Linq;
using CSharpToTypeScript.Emit;
using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Tests;

/// <summary>
/// Consumer-style compilations that reference only the BCL. The generator assembly is an analyzer in real builds,
/// so the attributes must come from the source the generator adds.
/// </summary>
public class ConsumerAttributeTests
{
    [Fact]
    public void Run_ConsumerWithoutGeneratorReference_ResolvesAttributesAndOmitsIgnoredMember()
    {
        const string source = """
            using CSharpToTypeScript;

            [TypeScriptExport]
            public class UserDto
            {
                public int Id { get; set; }
                [TypeScriptIgnore]
                public string PasswordHash { get; set; } = "";
                public string Email { get; set; } = "";
            }
            """;

        var compilation = TestCompilation.CreateWithoutGeneratorReference(source);
        Assert.DoesNotContain(compilation.ReferencedAssemblyNames, name => name.Name == "CSharpToTypeScript");

        var run = GeneratorTestHost.Run(compilation);

        var errors = run.Compilation.GetDiagnostics()
            .Concat(run.RunResult.Results.SelectMany(result => result.Diagnostics))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.Empty(errors);

        Assert.Equal(
            TypeScriptEmitter.Header + "\n" + """
                export interface UserDto {
                  id: number;
                  email: string;
                }

                """,
            run.Content);
    }
}
